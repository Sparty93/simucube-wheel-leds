// SimHub plugin: drives Simucube wheel LEDs (Savu Pro, Valo GT-23) through SC-API, because SimHub's
// own Simucube device builder can't match these wheels (they report a blank manufacturer id).
// Detects whichever supported wheel is attached and uses its WheelLayout.
//   DataUpdate (SimHub's game loop) only captures a small game-state snapshot.
//   A background thread renders it (WheelRenderer) and sends to the wheel only when a colour
//   changed; SC-API calls take ~15 ms, so they never run on SimHub's thread.
// Properties: SavuLedsPlugin.Connected, SavuLedsPlugin.Status (class name kept so SimHub keeps
// it enabled in PluginsActivation.json).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using AuraFxEngine;
using GameReaderCommon;
using SavuLeds;
using SimHub.Plugins;

[PluginDescription("Rev lights, flags, spotter, pit and start-up LEDs for Simucube Savu Pro and Valo GT-23 wheels (SC-API).")]
[PluginAuthor("Sparty93")]
[PluginName("Simucube Wheel LEDs")]
public class SavuLedsPlugin : IPlugin, IDataPlugin
{
	const int FrameMs = 33;   // ~30 updates/s: enough for rev lights, gentle on the wireless wheel link
	const int ReconnectMs = 5000;
	const int AuraCheckMs = 2000;

	// Per-car redline overrides by car model: { redline } or per gear. Same idea as the strip.
	static readonly Dictionary<string, double> CarRedlineOverrides = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
	{
		// { "Porsche 911 GT3 R (992)", 9200 },
	};

	public PluginManager PluginManager { get; set; }

	readonly WheelRenderer renderer = new WheelRenderer();
	readonly CarData cars = new CarData();   // per-car shift points: iRacing, then an optional data provider
	long nextCarCheck;
	readonly ScapDevice device = new ScapDevice(WheelLayout.SavuPro.ProductId, WheelLayout.ValoGt23.ProductId);
	volatile GameState state = new GameState();
	volatile bool running;
	Thread worker;

	volatile string layoutName = "";
	volatile string lastError = "";
	const int WheelCheckMs = 10000;
	const int SettleMs = 20000;     // a wheel must be attached this long before we take its LEDs
	const int IdleFrameMs = 66;     // ~15 updates/s when no game is running
	string lastUid;                 // the wheel we last drove (a different one attached = a swap)
	string restartedFor;            // the new wheel we already restarted Tuner for (once per swap)
	const int NoWheelMs = 15000;    // no wheel for this long, then one appears = plugged in (not a slow start)
	const int TunerFreshMs = 90000; // Tuner younger than this sets a wheel up fresh: no restart needed

	// How long Simucube Tuner has been running (ms); 0 if it isn't (or can't be read).
	static long TunerRunningFor()
	{
		long best = 0;
		foreach (var p in System.Diagnostics.Process.GetProcessesByName("sc-tuner"))
		{
			try { long ms = (long)(DateTime.Now - p.StartTime).TotalMilliseconds; if (ms > best) best = ms; }
			catch (Exception) { }
			p.Dispose();
		}
		return best;
	}
	readonly TunerGuard tunerGuard = new TunerGuard();

	bool CanRestartTuner()
	{
		return running && tunerGuard.Allows(System.Diagnostics.Stopwatch.GetTimestamp(), TunerGuard.SimulatorOpen) && running;
	}

	// Abort a blocked attempt, never queue a restart for later. Only touch our own session.
	bool RestartTuner()
	{
		const string exe = @"C:\Program Files\SimucubeTuner\sc-tuner.exe";
		try
		{
			if (!System.IO.File.Exists(exe)) throw new InvalidOperationException("Tuner executable missing");
			int session;
			using (var host = System.Diagnostics.Process.GetCurrentProcess()) session = host.SessionId;
			var tuners = System.Diagnostics.Process.GetProcessesByName("sc-tuner");
			try
			{
				foreach (var p in tuners)
				{
					if (p.SessionId != session) continue;
					if (!CanRestartTuner()) return BlockRestart();
					p.CloseMainWindow();
					if (!p.WaitForExit(3000))
					{
						if (!CanRestartTuner()) return BlockRestart();
						p.Kill();
						if (!p.WaitForExit(3000)) throw new TimeoutException("Tuner still running");
					}
				}
			}
			finally { foreach (var p in tuners) p.Dispose(); }
			if (!CanRestartTuner()) return BlockRestart();
			using (var child = System.Diagnostics.Process.Start(exe, "--tray"))
				if (child == null) throw new InvalidOperationException("Tuner did not start");
			lastError = DateTime.Now.ToString("HH:mm:ss ") + "wheel swapped: restarted Simucube Tuner";
			return true;
		}
		catch (Exception e)
		{
			lastError = DateTime.Now.ToString("HH:mm:ss ") + "Tuner restart failed: " + e.Message;
			device.SetStatus("Tuner restart failed: see LastError");
			return false;
		}
	}

	bool BlockRestart()
	{
		const string reason = "Tuner restart blocked: game active or idle state unconfirmed";
		lastError = DateTime.Now.ToString("HH:mm:ss ") + reason;
		device.SetStatus(reason);
		return false;
	}

	string carRaw;
	Dictionary<string, double> carTable;

	public void Init(PluginManager pluginManager)
	{
		this.AttachDelegate("Connected", () => device.IsOpen);
		this.AttachDelegate("Status", () => device.Status);
		this.AttachDelegate("Layout", () => layoutName);
		this.AttachDelegate("LastError", () => lastError);
		running = true;
		worker = new Thread(WorkerLoop) { IsBackground = true, Name = "SavuLeds" };
		worker.Start();
	}

	public void End(PluginManager pluginManager)
	{
		running = false;
		if (worker != null) worker.Join(2000);
		device.Close();
	}

	public void DataUpdate(PluginManager pm, ref GameData data)
	{
		var s = new GameState { GameRunning = data.GameRunning };
		tunerGuard.Observe(s.GameRunning, System.Diagnostics.Stopwatch.GetTimestamp());
		if (s.GameRunning)
		{
			if (Environment.TickCount - nextCarCheck >= 0) { nextCarCheck = Environment.TickCount + 500; cars.Update(pm); }
			s.Rpm = Num(pm, "DataCorePlugin.GameData.Rpms");
			string gear = Str(pm, "DataCorePlugin.GameData.Gear");
			s.TopGear = gear != "" && gear == Str(pm, "DataCorePlugin.GameData.CarSettings_MaxGears");
			s.Redline = ResolveRedline(pm, gear);
			s.RevStartRpm = GearValue(CarData.IracingLive(pm, "PlayerCarSLFirstRPM") ?? cars.RevStart, gear, ref startRaw, ref startTable);
			s.RevFullRpm = GearValue(CarData.IracingLive(pm, "PlayerCarSLLastRPM"), gear, ref fullRaw, ref fullTable);
			s.Rev = RevPattern(cars.RevLeds(pm));
			s.PitLimiter = On(pm, "DataCorePlugin.GameData.PitLimiterOn");
			s.CarLeft = On(pm, "DataCorePlugin.GameData.SpotterCarLeft");
			s.CarRight = On(pm, "DataCorePlugin.GameData.SpotterCarRight");
			s.Flag = ReadFlag(pm);
			s.EngineStarted = On(pm, "DataCorePlugin.GameData.EngineStarted");
			s.InPitLane = On(pm, "DataCorePlugin.GameData.IsInPitLane");
			s.SpeedKmh = Num(pm, "DataCorePlugin.GameData.SpeedKmh");
			if (s.InPitLane) s.PitLimitKmh = PitLimit(Str(pm, "DataCorePlugin.GameRawData.SessionData.WeekendInfo.TrackPitSpeedLimit"));
		}
		state = s;
	}

	// "80.00 kph" / "50.00 mph" -> km/h, parsed once per track.
	string pitLimitText;
	double pitLimitKmh;
	double PitLimit(string text)
	{
		if (text == pitLimitText) return pitLimitKmh;
		pitLimitText = text;
		var m = Regex.Match(text ?? "", "([0-9.]+)");
		double v = m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
		pitLimitKmh = (text ?? "").IndexOf("mph", StringComparison.OrdinalIgnoreCase) >= 0 ? v * 1.609344 : v;
		return pitLimitKmh;
	}

	// The car's LED pattern (CarData.RevLeds): {"rpm":[...],"col":["#AARRGGBB",...],"blink":7000,"ms":200,"bcol":"#AARRGGBB"}
	string revRaw;
	RevLeds rev;
	RevLeds RevPattern(string raw)
	{
		if (raw == revRaw) return rev;
		revRaw = raw;
		rev = null;
		if (string.IsNullOrEmpty(raw)) return null;
		try
		{
			var rpmM = Regex.Match(raw, "\"rpm\"\\s*:\\s*\\[([^\\]]*)\\]");
			var colM = Regex.Match(raw, "\"col\"\\s*:\\s*\\[([^\\]]*)\\]");
			if (!rpmM.Success || !colM.Success) return null;
			var rpms = new List<double>();
			foreach (string x in rpmM.Groups[1].Value.Split(',')) { double v; if (double.TryParse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) rpms.Add(v); }
			var cols = new List<Rgb>();
			foreach (Match m in Regex.Matches(colM.Groups[1].Value, "#([0-9A-Fa-f]{8})")) cols.Add(Argb(m.Groups[1].Value));
			if (rpms.Count == 0 || rpms.Count != cols.Count) return null;
			var r = new RevLeds { Rpm = rpms.ToArray(), Col = cols.ToArray() };
			var b = Regex.Match(raw, "\"blink\"\\s*:\\s*([0-9.]+)"); if (b.Success) r.Blink = double.Parse(b.Groups[1].Value, CultureInfo.InvariantCulture);
			var ms = Regex.Match(raw, "\"ms\"\\s*:\\s*(\\d+)"); if (ms.Success) r.Ms = int.Parse(ms.Groups[1].Value, CultureInfo.InvariantCulture);
			var bc = Regex.Match(raw, "\"bcol\"\\s*:\\s*\"#([0-9A-Fa-f]{8})\"");
			if (bc.Success && !bc.Groups[1].Value.StartsWith("00")) { r.HasBlinkCol = true; r.BlinkCol = Argb(bc.Groups[1].Value); }
			rev = r;
		}
		catch (Exception) { rev = null; }
		return rev;
	}

	static Rgb Argb(string hex8)
	{
		int v = int.Parse(hex8.Substring(2), NumberStyles.HexNumber);
		return Rgb.Hex(v);
	}

	// A per-gear table ({"1": 5000, ..., "ALL": 6900}), parsed only when it changes.
	string startRaw, fullRaw;
	Dictionary<string, double> startTable, fullTable;
	double GearValue(string now, string gear, ref string raw, ref Dictionary<string, double> table)
	{
		if (now != raw)
		{
			raw = now;
			table = new Dictionary<string, double>();
			foreach (Match m in Regex.Matches(now ?? "", "\"([^\"]+)\"\\s*:\\s*([0-9.]+)"))
				table[m.Groups[1].Value] = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
		}
		double v;
		return table != null && (table.TryGetValue(gear, out v) || table.TryGetValue("ALL", out v)) ? v : 0;
	}

	double ResolveRedline(PluginManager pm, string gear)
	{
		double v;
		string car = Str(pm, "DataCorePlugin.GameData.CarModel");
		if (car != "" && CarRedlineOverrides.TryGetValue(car, out v)) return v;

		// Car redline: iRacing's live shift light (blink, else optimal shift), else the car data (iRacing session
		// info, then an optional data provider): {"ALL": 8120} or per gear {"1": 7000, ...}
		string raw = CarData.IracingLive(pm, "PlayerCarSLBlinkRPM") ?? CarData.IracingLive(pm, "PlayerCarSLShiftRPM") ?? cars.Redline;
		if (raw != carRaw)
		{
			carRaw = raw;
			carTable = new Dictionary<string, double>();
			foreach (Match m in Regex.Matches(raw ?? "", "\"([^\"]+)\"\\s*:\\s*([0-9.]+)"))
				carTable[m.Groups[1].Value] = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
		}
		if (carTable != null && (carTable.TryGetValue(gear, out v) || carTable.TryGetValue("ALL", out v)) && v > 0) return v;

		v = Str(pm, "DataCorePlugin.CurrentGame") == "ProjectMotorRacing"
			? Num(pm, "DataCorePlugin.GameData.CarSettings_CurrentGearRedLineRPM")
			: Num(pm, "DataCorePlugin.GameData.CarSettings_RedLineRPM");
		if (v > 0) return v;
		return Num(pm, "DataCorePlugin.GameData.MaxRpm");
	}

	static Flag ReadFlag(PluginManager pm)
	{
		if (On(pm, "DataCorePlugin.GameData.Flag_Red")) return Flag.Red;
		if (On(pm, "DataCorePlugin.GameData.Flag_Black") || On(pm, "DataCorePlugin.GameData.Flag_Disqualified")) return Flag.Black;
		if (On(pm, "DataCorePlugin.GameData.Flag_Checkered")) return Flag.Checkered;
		if (On(pm, "DataCorePlugin.GameData.Flag_FullCourseCaution")) return Flag.FullCourseYellow;
		if (On(pm, "DataCorePlugin.GameData.Flag_Yellow")) return Flag.Yellow;
		if (On(pm, "DataCorePlugin.GameData.Flag_Orange")) return Flag.Orange;
		if (On(pm, "DataCorePlugin.GameData.Flag_Blue")) return Flag.Blue;
		if (On(pm, "DataCorePlugin.GameData.Flag_White")) return Flag.White;
		if (On(pm, "DataCorePlugin.GameData.Flag_Green")) return Flag.Green;
		return Flag.None;
	}

	static string Str(PluginManager pm, string name)
	{
		object v = pm.GetPropertyValue(name);
		return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
	}

	static double Num(PluginManager pm, string name)
	{
		object v = pm.GetPropertyValue(name);
		if (v == null) return 0;
		try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch (Exception) { return 0; }
	}

	static bool On(PluginManager pm, string name)
	{
		object v = pm.GetPropertyValue(name);
		if (v == null) return false;
		if (v is bool) return (bool)v;
		try { return Convert.ToDouble(v, CultureInfo.InvariantCulture) > 0; } catch (Exception) { return false; }
	}

	void WorkerLoop()
	{
		WheelLayout layout = null;
		var leds = new Rgb[0];
		var last = new Rgb[0];
		bool sentOnce = false;
		long nextConnect = 0, nextAuraCheck = 0, nextWheelCheck = 0, seenSince = 0, noWheelSince = 0;
		int wheelMismatches = 0;
		while (running)
		{
			long now = Environment.TickCount;
			if (!device.IsOpen)
			{
				if (now - nextConnect >= 0)
				{
					nextConnect = now + 1000;
					try
					{
						// Opening a wheel while Tuner is still setting it up (just after a swap) has jammed
						// Tuner's LED link, so only open one that has been attached for SettleMs.
						if (device.AttachedProduct() == null)
						{
							seenSince = 0; device.SetStatus("no supported wheel attached");
							if (noWheelSince == 0) noWheelSince = now;
						}
						else if (seenSince == 0)
						{
							seenSince = now; device.SetStatus("wheel attached, waiting for it to settle");
							// A different wheel than last time (a swap): the new wheel's LEDs have locked up every
							// time until Simucube Tuner was restarted (seen repeatedly). So restart Tuner first,
							// only with confirmed idle state, and let the wheel settle from then.
							string uid = device.AttachedUid();
							bool swapped = lastUid != null && uid != null && uid != lastUid;
							// Also a wheel plugged in after the plugin started with none attached: no wheel to
							// compare with, but the same jam (Savu Pro plugged in after SimHub started, 2026-12-18).
							// Not when Tuner has only just started (sign-in, or Tuner restarted): it sets the wheel
							// up fresh then, and the base takes a few seconds to show it anyway (NoWheelMs).
							bool pluggedIn = lastUid == null && uid != null && noWheelSince != 0 && now - noWheelSince >= NoWheelMs
								&& TunerRunningFor() >= TunerFreshMs;
							noWheelSince = 0;
							// Once per new wheel: the restart itself detaches the wheel for a moment, and lastUid only
							// changes when we connect, so without this every reattach counted as a new swap and
							// restarted Tuner again, about once a minute, before the wheel could ever connect
							// (Tuner 3.2.3, 2026-12-18).
							if ((swapped || pluggedIn) && uid != restartedFor)
							{
								restartedFor = uid;
								if (RestartTuner()) { seenSince = Environment.TickCount; device.SetStatus("wheel swapped: restarted Simucube Tuner, waiting for it to settle"); }
							}
						}
						else if (now - seenSince >= SettleMs && device.Connect())
						{
							// Whichever supported wheel is attached; swapping wheels reconnects here.
							layout = WheelLayout.ForProduct(device.ProductId);
							layoutName = layout.Name;
							lastUid = device.Uid;
							restartedFor = null;   // connected: the next swap (even back to this wheel) restarts again
							nextWheelCheck = Environment.TickCount + WheelCheckMs;
							leds = new Rgb[layout.LedCount];
							last = new Rgb[layout.LedCount];
							sentOnce = false;
							seenSince = 0;
						}
						else if (seenSince != 0 && now - seenSince >= SettleMs) nextConnect = now + ReconnectMs;   // open failed
					}
					catch (Exception) { }
				}
				Thread.Sleep(200);
				continue;
			}
			try
			{
				if (now - nextAuraCheck >= 0)
				{
					nextAuraCheck = now + AuraCheckMs;
					renderer.CheckAuraChanges();
				}

				// A swapped, sleeping or reconnected wheel leaves a dead handle: reopen it (Connect picks the attached wheel).
				if (now - nextWheelCheck >= 0)
				{
					nextWheelCheck = now + WheelCheckMs;
					if (!device.StillConnected()) { lastError = DateTime.Now.ToString("HH:mm:ss ") + "handle disconnected, reopening"; device.Close(); continue; }
					// A quick swap leaves the old handle "connected" and accepting updates, so also
					// check which wheel is actually attached. A different (or no) wheel: close; the
					// connect path then waits SettleMs and opens the new one with its own layout.
					// Needs two checks in a row, so one failed enumeration can't blank the wheel mid-race.
					string attachedUid = device.AttachedUid();
					wheelMismatches = attachedUid != device.Uid ? wheelMismatches + 1 : 0;
					if (wheelMismatches >= 2) { wheelMismatches = 0; lastError = DateTime.Now.ToString("HH:mm:ss ") + "wheel changed, reconnecting"; device.Close(); continue; }
				}

				renderer.Render(layout, state, Clock.NowSeconds(), leds);
				bool changed = !sentOnce;
				for (int i = 0; !changed && i < leds.Length; i++)
					changed = leds[i].R != last[i].R || leds[i].G != last[i].G || leds[i].B != last[i].B;
				if (changed)
				{
					if (device.Send(leds)) { Array.Copy(leds, last, leds.Length); sentOnce = true; }
				}
			}
			catch (Exception e)
			{
				// Never stop silently: report it, drop the connection and reconnect.
				lastError = DateTime.Now.ToString("HH:mm:ss ") + e.GetType().Name + ": " + e.Message;
				device.Close();
			}
			Thread.Sleep(state.GameRunning ? FrameMs : IdleFrameMs);
		}
	}
}

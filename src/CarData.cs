// Per-car shift points by gear, for the rev lights. Sources, in order:
//   1. iRacing: the car's own shift lights. Live for the current gear (PlayerCarSL*RPM in the telemetry,
//      used by SavuLedsPlugin directly), and the session info (DriverCarSLShiftRPM / SLFirstRPM) as a
//      whole-car value. This is the only source shipped.
//   2. Optional data provider: car files in C:\ProgramData\SimucubeWheelLeds\cardata (manifest.json +
//      one JSON per car, see DATA-PROVIDERS.md). Nothing is installed there by default. Adds per-gear
//      points, the car's LED colour pattern, and data for games other than iRacing.
//   3. Nothing known: SimHub's own redline.
// JSON shape: {"1":7375,"2":7375,...,"ALL":7450}. Resolved once per car change.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SimHub.Plugins;

sealed class CarData
{
	// Shared by every Windows account (SimHub runs in whoever is signed in).
	static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SimucubeWheelLeds", "cardata");
	static readonly Dictionary<string, string> GameFolders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		{ "IRacing", "iracing" }, { "AssettoCorsaCompetizione", "assettocorsacompetizione" }, { "AssettoCorsa", "assettocorsa" },
		{ "Automobilista2", "automobilista2" }, { "LMU", "lmu" }, { "AssettoCorsaEVO", "assettocorsaevo" },
	};

	Dictionary<string, string> manifest;   // "folder|carId" -> relative path
	string carKey;
	long nextIracingCheck;
	public string Redline { get; private set; }
	// RPM per gear where the car's first shift light comes on (same JSON shape); the LEDs sweep from here
	// to Redline. Without it they started at a fixed fraction of the redline: far too early in high gears
	// (e.g. BMW M4 EVO GT4 6th: lights 6900-7000, ours from ~5250).
	public string RevStart { get; private set; }
	public readonly RevPattern Pattern = new RevPattern();
	public string Source { get; private set; }

	public void Update(PluginManager pm)
	{
		string game = Convert.ToString(pm.GetPropertyValue("DataCorePlugin.CurrentGame")) ?? "";
		string car = Convert.ToString(pm.GetPropertyValue("DataCorePlugin.GameData.CarId")) ?? "";
		string key = game + "|" + car;
		if (key == carKey)
		{
			// iRacing's session info can arrive after the car id: retry its fallback every 2 s.
			if (Redline == null && car.Length > 0 && Environment.TickCount - nextIracingCheck >= 0) IracingFallback(pm);
			return;
		}
		carKey = key;
		Redline = null;
		RevStart = null;
		Pattern.Clear();
		Source = null;
		if (car.Length == 0) return;

		// iRacing: its own shift lights first. A data provider's file is still read for the LED colour pattern (and
		// its per-gear points when iRacing's session info hasn't arrived yet).
		bool iracing = string.Equals(game, "IRacing", StringComparison.OrdinalIgnoreCase);
		if (iracing) IracingFallback(pm);
		string folder;
		if (GameFolders.TryGetValue(game, out folder))
		{
			string iracingRedline = Redline, iracingStart = RevStart;
			try { string fromFile = FromProvider(folder, car); if (Redline == null && fromFile != null) { Redline = fromFile; Source = "provider"; } }
			catch { }
			if (iracingRedline != null) { Redline = iracingRedline; RevStart = iracingStart; Source = "iracing"; }
		}
		if (Redline == null) IracingFallback(pm);
	}

	void IracingFallback(PluginManager pm)
	{
		nextIracingCheck = Environment.TickCount + 2000;
		object v = pm.GetPropertyValue("DataCorePlugin.GameRawData.SessionData.DriverInfo.DriverCarSLShiftRPM");
		double rpm;
		if (v != null && double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out rpm) && rpm > 1000)
		{
			Redline = "{\"ALL\":" + ((int)rpm).ToString(CultureInfo.InvariantCulture) + "}";
			object f = pm.GetPropertyValue("DataCorePlugin.GameRawData.SessionData.DriverInfo.DriverCarSLFirstRPM");
			double first;
			if (f != null && double.TryParse(Convert.ToString(f, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out first) && first > 500 && first < rpm)
				RevStart = "{\"ALL\":" + ((int)first).ToString(CultureInfo.InvariantCulture) + "}";
			Source = "iracing";
		}
	}

	string FromProvider(string folder, string car)
	{
		if (manifest == null) manifest = LoadManifest();
		string rel;
		if (!manifest.TryGetValue(folder + "|" + car, out rel)) return null;
		string path = Path.Combine(Root, rel.Replace('/', '\\'));
		if (!File.Exists(path)) return null;
		string json = File.ReadAllText(path);
		Pattern.Load(json);

		// "ledRpm": [ { "R": [...], "N": [...], "1": [7375, ...], ... } ]  -> first number per gear
		int at = json.IndexOf("\"ledRpm\"", StringComparison.Ordinal);
		if (at < 0) return null;
		// Per gear: [shift/blink rpm, LED1 rpm, LED2 rpm, ...]; 0 = unused LED. Start = lowest LED rpm.
		var gears = new SortedDictionary<int, int>();
		var starts = new SortedDictionary<int, int>();
		foreach (Match m in Regex.Matches(json.Substring(at), "\"(\\d+)\"\\s*:\\s*\\[([0-9,\\s]+)\\]"))
		{
			int g = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
			if (gears.ContainsKey(g)) continue;
			string[] parts = m.Groups[2].Value.Split(',');
			int shift, lo = int.MaxValue, v;
			if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out shift) || shift <= 0) continue;
			for (int i = 1; i < parts.Length; i++)
				if (int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v > 0 && v < lo) lo = v;
			gears[g] = shift;
			if (lo < shift) starts[g] = lo;
		}
		if (gears.Count == 0) return null;
		RevStart = Json(starts);
		return Json(gears);
	}

	static string Json(SortedDictionary<int, int> map)
	{
		if (map.Count == 0) return null;
		var sb = new StringBuilder("{");
		int top = 0;
		foreach (var kv in map) { sb.Append('"').Append(kv.Key).Append("\":").Append(kv.Value).Append(','); top = kv.Value; }
		return sb.Append("\"ALL\":").Append(top).Append('}').ToString();
	}

	static Dictionary<string, string> LoadManifest()
	{
		var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		string file = Path.Combine(Root, "manifest.json");
		if (!File.Exists(file)) return map;
		string json = File.ReadAllText(file);
		// Entries look like { "carName": "...", "carId": "mx5 mx52016", "path": "iracing/mx5-mx52016.json" }
		foreach (Match m in Regex.Matches(json, "\"carId\"\\s*:\\s*\"([^\"]*)\"\\s*,\\s*\"path\"\\s*:\\s*\"([^\"/]+)/([^\"]+)\""))
			map[m.Groups[2].Value + "|" + m.Groups[1].Value] = m.Groups[2].Value + "/" + m.Groups[3].Value;
		return map;
	}

	// iRacing: the car's own shift lights, live for the current gear (the exact values the in-car dash
	// uses). PlayerCarSLFirstRPM = first light, SLLastRPM = all lit, SLBlinkRPM = flashing, SLShiftRPM =
	// optimal shift. Returned as {"ALL": rpm} so the strip and wheel parse them like the per-gear tables;
	// null when not iRacing or not provided (then the session / provider tables above are used).
	// AuraFx.CarRevLeds: the car's light pattern for the current gear, timed to its live shift points.
	public string RevLeds(PluginManager pm)
	{
		string gear = Convert.ToString(pm.GetPropertyValue("DataCorePlugin.GameData.Gear")) ?? "";
		double first = IracingLiveNum(pm, "PlayerCarSLFirstRPM"), full = IracingLiveNum(pm, "PlayerCarSLLastRPM");
		double blink = IracingLiveNum(pm, "PlayerCarSLBlinkRPM");
		if (blink <= 0) blink = IracingLiveNum(pm, "PlayerCarSLShiftRPM");
		double fallback = Num(pm, "DataCorePlugin.GameData.CarSettings_RedLineRPM");
		if (fallback <= 0) fallback = Num(pm, "DataCorePlugin.GameData.MaxRpm");
		return Pattern.Json(gear, first, full, blink, fallback);
	}

	static double Num(PluginManager pm, string prop)
	{
		double v;
		object o = pm.GetPropertyValue(prop);
		return o != null && double.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
	}

	static double IracingLiveNum(PluginManager pm, string var)
	{
		if (!string.Equals(Convert.ToString(pm.GetPropertyValue("DataCorePlugin.CurrentGame")), "IRacing", StringComparison.OrdinalIgnoreCase)) return 0;
		double v = Num(pm, "DataCorePlugin.GameRawData.Telemetry." + var);
		return v >= 500 ? v : 0;
	}

	public static string IracingLive(PluginManager pm, string var)
	{
		if (!string.Equals(Convert.ToString(pm.GetPropertyValue("DataCorePlugin.CurrentGame")), "IRacing", StringComparison.OrdinalIgnoreCase)) return null;
		object v = pm.GetPropertyValue("DataCorePlugin.GameRawData.Telemetry." + var);
		double rpm;
		if (v == null || !double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out rpm) || rpm < 500) return null;
		return "{\"ALL\":" + ((int)rpm).ToString(CultureInfo.InvariantCulture) + "}";
	}}

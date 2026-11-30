// Background glow for the wheel: renders the current ASUS Armoury Crate "Aura" lighting effect for any
// number of LEDs, so the wheel matches the PC's lighting. Without Armoury Crate (no LastScript.xml) it
// uses a built-in animated lime/cyan wave.
//
// Aura writes the active effect to LastScript.xml as waves bound to colour channels (HUE,
// SATURATION, LIGHTNESS, ALPHA). Each wave is a shape evaluated over LED position and time.
// The file is parsed only when it changes; rendering is a few wave evaluations per LED.
// Some details of Aura's wave parameters are best guesses from real effects.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;

namespace AuraFxEngine
{
	// Smooth wall-clock time. DateTime.UtcNow on .NET Framework only ticks every ~15.6 ms, which
	// against SimHub's 16.7 ms frames makes motion step unevenly. This uses the high-resolution
	// performance counter, anchored to the wall clock and re-anchored every 10 minutes so the
	// strip and keyboard (separate processes) stay in phase.
	public static class Clock
	{
		static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
		static readonly object Gate = new object();
		static long anchorTicks;
		static double anchorSeconds = -1;

		public static double NowSeconds()
		{
			long ticks = System.Diagnostics.Stopwatch.GetTimestamp();
			lock (Gate)
			{
				double elapsed = (double)(ticks - anchorTicks) / System.Diagnostics.Stopwatch.Frequency;
				if (anchorSeconds < 0 || elapsed > 600)
				{
					anchorTicks = ticks;
					anchorSeconds = (DateTime.UtcNow - Epoch).TotalSeconds;
					elapsed = 0;
				}
				return anchorSeconds + elapsed;
			}
		}
	}

	public sealed class AuraRenderer
	{
		public const string DefaultScriptPath = @"C:\Program Files (x86)\LightingService\script\LastScript.xml";

		// Devices whose effect we mirror, best first: the fan/ARGB strips look most like an LED strip.
		static readonly string[] DevicePriority = { "AddressableStrip", "L_Strip", "Mainboard_Master", "DIMM", "VGA card" };

		readonly string path;
		DateTime loadedStamp = DateTime.MinValue;
		Channel[] channels = DefaultChannels(); // HUE, SAT, LIGHT, ALPHA (null = unbound)
		double[] init = { 0, 1, 0.5, 1 };

		public int Version { get; private set; }
		public string Source { get; private set; }

		// False when every bound wave is static (no freq/velocity, no random): one render is enough.
		public bool IsAnimated
		{
			get
			{
				foreach (var c in channels) if (c != null && c.Animated) return true;
				return false;
			}
		}

		public AuraRenderer(string scriptPath = DefaultScriptPath)
		{
			path = scriptPath;
			Source = "built-in lime/cyan";
			CheckForChanges();
		}

		// Cheap: one file timestamp. Re-parses only when Aura rewrote the effect.
		public bool CheckForChanges()
		{
			try
			{
				if (!File.Exists(path)) return false;
				var stamp = File.GetLastWriteTimeUtc(path);
				if (stamp == loadedStamp) return false;
				loadedStamp = stamp;
				Load();
				Version++;
				return true;
			}
			catch (Exception)
			{
				return false; // keep the last good effect
			}
		}

		// Renders n LEDs at time t (seconds) into rgb (3 bytes per LED), scaled by brightness.
		public void Render(int n, double t, double brightness, byte[] rgb)
		{
			var ch = channels;
			for (int i = 0; i < n; i++)
			{
				double x = n > 1 ? (double)i / n : 0; // 0..1 along the device
				double h = ch[0] != null ? ch[0].Value(x, t) : init[0];
				double s = ch[1] != null ? ch[1].Value(x, t) : init[1];
				double l = ch[2] != null ? ch[2].Value(x, t) : init[2];
				double a = ch[3] != null ? ch[3].Value(x, t) : init[3];
				double r, g, b;
				Hsl(h, s, l, out r, out g, out b);
				double k = a * brightness * 255;
				rgb[i * 3] = Clamp(r * k);
				rgb[i * 3 + 1] = Clamp(g * k);
				rgb[i * 3 + 2] = Clamp(b * k);
			}
		}

		static byte Clamp(double v) { return v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5); }

		static void Hsl(double h, double s, double l, out double r, out double g, out double b)
		{
			h = (h % 1 + 1) % 1 * 360;
			s = Math.Max(0, Math.Min(1, s));
			l = Math.Max(0, Math.Min(1, l));
			double c = (1 - Math.Abs(2 * l - 1)) * s;
			double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
			double m = l - c / 2;
			if (h < 60) { r = c; g = x; b = 0; }
			else if (h < 120) { r = x; g = c; b = 0; }
			else if (h < 180) { r = 0; g = c; b = x; }
			else if (h < 240) { r = 0; g = x; b = c; }
			else if (h < 300) { r = x; g = 0; b = c; }
			else { r = c; g = 0; b = x; }
			r += m; g += m; b += m;
		}

		// ------------------------------------------------------------------ parsing

		void Load()
		{
			var doc = new XmlDocument();
			doc.Load(path);
			var root = doc.DocumentElement;

			// viewport group -> device types it covers
			var groupTypes = new Dictionary<string, List<string>>();
			foreach (XmlElement grp in root.SelectNodes("viewport/group"))
			{
				var types = new List<string>();
				foreach (XmlElement dev in grp.SelectNodes("device")) types.Add(Text(dev, "type"));
				groupTypes[grp.GetAttribute("key")] = types;
			}

			// queue: effect key -> (viewport, layer), skipping one-shot or timed effects
			var queue = new List<KeyValuePair<string, int>>();
			var effectViewport = new Dictionary<string, string>();
			foreach (XmlElement q in root.SelectNodes("effectProvider/queue/effect"))
			{
				string key = q.GetAttribute("key");
				double duration = Num(q, "duration", -1);
				if (duration >= 0) continue; // timed/reactive effects don't describe the steady look
				effectViewport[key] = Text(q, "viewport");
				queue.Add(new KeyValuePair<string, int>(key, (int)Num(q, "layer", 0)));
			}
			queue.Sort((a, b) => a.Value.CompareTo(b.Value)); // lower layers first

			var effects = new Dictionary<string, XmlElement>();
			foreach (XmlElement e in root.SelectNodes("effectList/effect")) effects[e.GetAttribute("key")] = e;

			foreach (var deviceType in DevicePriority)
			{
				var merged = new Channel[4];
				double[] mergedInit = null;
				bool any = false;
				foreach (var q in queue)
				{
					List<string> types;
					if (!groupTypes.TryGetValue(effectViewport[q.Key], out types) || !types.Contains(deviceType)) continue;
					XmlElement eff;
					if (!effects.TryGetValue(q.Key, out eff)) continue;
					any = true;
					if (mergedInit == null) mergedInit = ReadInit(eff);
					foreach (XmlElement w in eff.SelectNodes("waveList/wave"))
					{
						var slotNode = (XmlElement)w.SelectSingleNode("bindToSlot/slot");
						int slot = SlotIndex(slotNode == null ? null : slotNode.GetAttribute("key"));
						if (slot >= 0) merged[slot] = new Channel(w, slot == 0);
					}
				}
				if (!any) continue;
				channels = merged;
				init = mergedInit ?? init;
				Source = deviceType;
				return;
			}
		}

		static int SlotIndex(string key)
		{
			switch (key)
			{
				case "HUE": return 0;
				case "SATURATION": return 1;
				case "LIGHTNESS": return 2;
				case "ALPHA": return 3;
				default: return -1;
			}
		}

		static double[] ReadInit(XmlElement eff)
		{
			var c = (XmlElement)eff.SelectSingleNode("initColor");
			if (c == null) return new double[] { 0, 1, 0.5, 1 };
			return new[] { Num(c, "hue", 0), Num(c, "saturation", 1), Num(c, "lightness", 0.5), Num(c, "alpha", 1) };
		}

		internal static string Text(XmlElement e, string name)
		{
			var n = e.SelectSingleNode(name);
			return n == null ? "" : n.InnerText.Trim();
		}

		internal static double Num(XmlElement e, string name, double fallback)
		{
			double v;
			return double.TryParse(Text(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : fallback;
		}

		// The built-in lime/cyan effect, used when there is no Aura file.
		static Channel[] DefaultChannels()
		{
			double[] ph = { 0, 0.2475, 0.495, 0.75, 1 };
			return new[]
			{
				Channel.Custom("ShortPathLinearWave", 0.1, ph, new[] { 0.205933680029913, 0.522875815629959, 0.522875815629959, 0.205933680029913, 0.205933680029913 }, true),
				Channel.Custom("CustomLinearWave", 0.1, ph, new[] { 0.989637306311546, 1, 1, 0.989637306311546, 0.989637306311546 }, false),
				Channel.Custom("CustomLinearWave", 0.1, ph, new[] { 0.621568627655506, 0.5, 0.5, 0.621568627655506, 0.621568627655506 }, false),
				null,
			};
		}

		// ------------------------------------------------------------------ waves

		sealed class Channel
		{
			string type;
			double min = 0, max = 1, tile = 1, freq = 0, phase = 0, start = 0, velocity = 0, length = 1, balance = 0;
			double[] nodePhase, nodeValue;
			bool isHue;

			Channel() { }

			public Channel(XmlElement w, bool hue)
			{
				isHue = hue;
				type = Text(w, "type");
				min = Num(w, "min", 0);
				max = Num(w, "max", 1);
				length = Math.Max(1, Num(w, "length", 1));
				tile = Num(w, "tile", 1);
				freq = Num(w, "freq", 0);
				phase = Num(w, "phase", 0);
				start = Num(w, "start", 0);
				velocity = Num(w, "velocity", 0);
				balance = Num(w, "balance", 0);
				var nodes = w.SelectNodes("customized/node");
				if (nodes.Count > 0)
				{
					var list = new List<KeyValuePair<double, double>>();
					foreach (XmlElement n in nodes) list.Add(new KeyValuePair<double, double>(Num(n, "phase", 0), Num(n, "fx", 0)));
					list.Sort((a, b) => a.Key.CompareTo(b.Key));
					nodePhase = new double[list.Count];
					nodeValue = new double[list.Count];
					for (int i = 0; i < list.Count; i++) { nodePhase[i] = list[i].Key; nodeValue[i] = list[i].Value; }
				}
			}

			public bool Animated { get { return freq != 0 || velocity != 0 || type == "RandomWave"; } }

			public static Channel Custom(string type, double freq, double[] phases, double[] values, bool hue)
			{
				return new Channel { type = type, freq = freq, nodePhase = phases, nodeValue = values, isHue = hue, length = 16 };
			}

			// x: 0..1 along the device; t: seconds.
			public double Value(double x, double t)
			{
				// Position term: tile copies of the pattern along the device, offset by start/velocity
				// (start and velocity in device lengths, a best guess), scrolling at freq per second.
				double u = phase + tile * (x - start / length) - freq * t - velocity * t / length;
				u -= Math.Floor(u);
				double s = Shape(u);
				if (nodeValue != null && (type == "ShortPathLinearWave" || type.StartsWith("Custom") || type.StartsWith("Symmetric")))
					return s; // node values are already absolute (0..1 hue etc.)
				return min + (max - min) * s;
			}

			double Shape(double u)
			{
				switch (type)
				{
					case "ConstantWave": return 1;
					case "SawToothWave": return u;
					case "TriangleWave": return 1 - Math.Abs(2 * u - 1);
					case "SineWave":
					case "StretchSineWave": return 0.5 - 0.5 * Math.Cos(2 * Math.PI * u);
					case "HalfSineWave": return Math.Sin(Math.PI * u);
					case "QuarterSineWave": return Math.Sin(Math.PI * u / 2);
					case "SquareWave": return u < (balance > 0 && balance < 1 ? balance : 0.5) ? 1 : 0;
					case "RandomWave": return Hash(Math.Floor(u * 8));
					case "CustomStepWave": return Nodes(u, step: true);
					case "SymmetricCustomWave": return Nodes(u < 0.5 ? 2 * u : 2 - 2 * u, step: false);
					case "ShortPathLinearWave":
					case "CustomLinearWave": return Nodes(u, step: false);
					default: return nodeValue != null ? Nodes(u, step: false) : 1;
				}
			}

			double Nodes(double u, bool step)
			{
				if (nodeValue == null || nodeValue.Length == 0) return 1;
				int n = nodeValue.Length;
				if (u <= nodePhase[0]) return nodeValue[0];
				for (int i = 1; i < n; i++)
				{
					if (u > nodePhase[i]) continue;
					double a = nodeValue[i - 1], b = nodeValue[i];
					if (step) return a;
					double span = nodePhase[i] - nodePhase[i - 1];
					double f = span > 0 ? (u - nodePhase[i - 1]) / span : 1;
					if (isHue && type == "ShortPathLinearWave")
					{
						double d = b - a;
						if (d > 0.5) d -= 1; else if (d < -0.5) d += 1; // shortest way round the colour wheel
						return a + d * f;
					}
					return a + (b - a) * f;
				}
				return nodeValue[n - 1];
			}

			static double Hash(double k)
			{
				double v = Math.Sin(k * 12.9898 + 78.233) * 43758.5453;
				return v - Math.Floor(v);
			}
		}
	}
}

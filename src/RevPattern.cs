// The car's shift-light pattern for the current gear, so the wheel copies the car's dash: same direction,
// colours and progression, interpolated over however many LEDs the wheel has.
//   Pattern (which LED, in which order, which colour, blink colour/rate): from a data provider's car file
//   (ledRpm, ledColor, redlineBlinkInterval; see DATA-PROVIDERS.md). Without one: a default that fills
//   from both ends to the centre, green -> yellow -> red.
//   Timing: in iRacing the car's live shift-light points for the gear (first light, all lit, blink: the
//   in-car dash's own values); the pattern's LED thresholds are stretched to fit them exactly.
// JSON: {"rpm":[...per car LED, left to right; 0 = unused],"col":["#AARRGGBB",...],
//        "blink":7000,"ms":200,"bcol":"#AARRGGBB"}   (bcol alpha 0 = flash the pattern's own colours)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

sealed class RevPattern
{
	static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

	// Loaded provider pattern (null = none: default pattern).
	string[] colours;                       // [0] = blink colour, [1..M] = LED colours
	readonly Dictionary<string, int[]> gears = new Dictionary<string, int[]>();   // gear -> [blink, LED1..LEDM]
	int blinkMs = 200;
	string cacheKey, cacheJson;

	public void Clear() { colours = null; gears.Clear(); blinkMs = 200; cacheKey = null; }

	public void Load(string json)
	{
		Clear();
		var c = Regex.Match(json, "\"ledColor\"\\s*:\\s*\\[([^\\]]*)\\]");
		if (c.Success)
		{
			var list = new List<string>();
			foreach (Match m in Regex.Matches(c.Groups[1].Value, "\"(#[0-9A-Fa-f]{8})\"")) list.Add(m.Groups[1].Value.ToUpperInvariant());
			colours = list.ToArray();
		}
		var b = Regex.Match(json, "\"redlineBlinkInterval\"\\s*:\\s*(\\d+)");
		if (b.Success) blinkMs = Math.Max(50, int.Parse(b.Groups[1].Value, Inv));
		int at = json.IndexOf("\"ledRpm\"", StringComparison.Ordinal);
		if (at < 0) return;
		foreach (Match m in Regex.Matches(json.Substring(at), "\"(\\w+)\"\\s*:\\s*\\[([0-9,\\s]+)\\]"))
		{
			if (gears.ContainsKey(m.Groups[1].Value)) continue;
			string[] parts = m.Groups[2].Value.Split(',');
			var arr = new int[parts.Length];
			for (int i = 0; i < parts.Length; i++) int.TryParse(parts[i].Trim(), NumberStyles.Integer, Inv, out arr[i]);
			gears[m.Groups[1].Value] = arr;
		}
		if (colours == null || gears.Count == 0) { colours = null; gears.Clear(); }
	}

	// first/full/blink: the car's live points (0 = unknown); fallback = a redline to scale the default by.
	public string Json(string gear, double first, double full, double blink, double fallbackRedline)
	{
		string key = gear + "|" + first + "|" + full + "|" + blink + "|" + fallbackRedline;
		if (key == cacheKey) return cacheJson;
		cacheKey = key;
		cacheJson = Build(gear, first, full, blink, fallbackRedline);
		return cacheJson;
	}

	string Build(string gear, double first, double full, double blink, double fallbackRedline)
	{
		int[] arr = null;
		if (colours != null && !gears.TryGetValue(gear ?? "", out arr))
			foreach (var kv in gears) { int g; if (int.TryParse(kv.Key, out g)) { arr = kv.Value; break; } }

		double[] rpm;
		string[] col;
		string bcol = "#00000000";
		int ms = blinkMs;
		if (arr != null && arr.Length > 1)
		{
			int n = arr.Length - 1;
			rpm = new double[n];
			col = new string[n];
			double lo = double.MaxValue, hi = 0;
			for (int i = 0; i < n; i++)
			{
				rpm[i] = arr[i + 1];
				col[i] = i + 1 < colours.Length ? colours[i + 1] : "#FFFFFFFF";
				if (rpm[i] > 0) { lo = Math.Min(lo, rpm[i]); hi = Math.Max(hi, rpm[i]); }
			}
			if (colours.Length > 0) bcol = colours[0];
			// Fit the pattern to the car's live first light -> all lit, keeping its shape.
			if (first > 0 && full > first && hi > lo)
				for (int i = 0; i < n; i++) if (rpm[i] > 0) rpm[i] = first + (rpm[i] - lo) * (full - first) / (hi - lo);
			if (blink <= 0) blink = arr[0] > 0 ? arr[0] : hi;
		}
		else
		{
			// Default: 12 LEDs filling from both ends to the centre, green -> yellow -> red.
			if (!(full > 0)) full = blink > 0 ? blink : fallbackRedline;
			if (!(first > 0 && first < full)) first = full * 0.65;
			if (blink <= 0) blink = full;
			const int n = 12;
			rpm = new double[n];
			col = new string[n];
			for (int i = 0; i < n; i++)
			{
				int step = Math.Min(i, n - 1 - i);   // 0 at the ends .. 5 in the centre
				double f = step / 5.0;
				rpm[i] = full > 0 ? first + f * (full - first) : 0;
				col[i] = f < 0.45 ? "#FF00FF00" : f < 0.75 ? "#FFFFC800" : "#FFFF0000";
			}
			bcol = "#FF0040FF";
			ms = 100;
		}

		var sb = new StringBuilder("{\"rpm\":[");
		for (int i = 0; i < rpm.Length; i++) sb.Append(i > 0 ? "," : "").Append(((int)Math.Round(rpm[i])).ToString(Inv));
		sb.Append("],\"col\":[");
		for (int i = 0; i < col.Length; i++) sb.Append(i > 0 ? "," : "").Append('"').Append(col[i]).Append('"');
		sb.Append("],\"blink\":").Append(((int)Math.Round(blink)).ToString(Inv)).Append(",\"ms\":").Append(ms).Append(",\"bcol\":\"").Append(bcol).Append("\"}");
		return sb.ToString();
	}
}

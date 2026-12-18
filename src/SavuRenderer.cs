// Simucube wheel LED effects: game state in, RGB colours out. No hardware or SimHub code, so the
// demo and the SimHub plugin share it. Each supported wheel has a WheelLayout built from its
// verified LED map (savu_pro_led_map.json, valo_gt23_led_map.json).
using System;
using System.Collections.Generic;
using AuraFxEngine;

namespace SavuLeds
{
	public struct Rgb
	{
		public byte R, G, B;
		public Rgb(byte r, byte g, byte b) { R = r; G = g; B = b; }
		public static Rgb Hex(int v) { return new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); }
		public Rgb Scale(double k)
		{
			return new Rgb((byte)Math.Min(255, R * k), (byte)Math.Min(255, G * k), (byte)Math.Min(255, B * k));
		}
	}

	public enum Flag { None, Green, Yellow, FullCourseYellow, Blue, White, Black, Checkered, Red, Orange }

	// Everything the effects need, captured once per SimHub update.
	// The car's shift-light pattern for the current gear (AuraFx.CarRevLeds), left to right.
	public sealed class RevLeds
	{
		public double[] Rpm;   // per car LED; 0 = unused
		public Rgb[] Col;
		public double Blink;
		public int Ms = 200;
		public bool HasBlinkCol;
		public Rgb BlinkCol;

		// Device LED j of n (left to right): spread the car's pattern over n LEDs, each with its own
		// switch-on rpm interpolated between the neighbouring car LEDs (a smooth progression, same
		// direction and colour bands). Threshold 0 = unused (a gap in the car's pattern).
		public void At(int j, int n, out double threshold, out Rgb colour)
		{
			int m = Rpm.Length;
			double u = (j + 0.5) * m / n - 0.5;
			int k = Math.Max(0, Math.Min(m - 1, (int)Math.Round(u)));
			colour = Col[k];
			if (Rpm[k] <= 0) { threshold = 0; return; }
			int i0 = Math.Max(0, Math.Min(m - 1, (int)Math.Floor(u))), i1 = Math.Min(m - 1, i0 + 1);
			double f = Math.Max(0, Math.Min(1, u - i0));
			double t0 = Rpm[i0] > 0 ? Rpm[i0] : Rpm[k], t1 = Rpm[i1] > 0 ? Rpm[i1] : Rpm[k];
			threshold = t0 + (t1 - t0) * f;
		}
	}

	public sealed class GameState
	{
		public bool GameRunning;
		public double Rpm, Redline;       // redline already resolved (car-specific); 0 = unknown
		public double RevStartRpm, RevFullRpm;   // car's own first light / all lit (0 = unknown: fixed fraction)
		public RevLeds Rev;                      // the car's light pattern (null: built-in bar below)
		public bool TopGear, PitLimiter;
		public bool CarLeft, CarRight;
		public Flag Flag;
		public bool EngineStarted;          // rising edge triggers the start-up animation
		public bool InPitLane;
		public double SpeedKmh, PitLimitKmh; // pit limit 0 = unknown
	}

	// Where things are on one wheel. Groups show flags (all) and the spotter (left/right).
	public sealed class WheelLayout
	{
		public string ProductId, Name;
		public int LedCount;
		public int[] Rev;                         // rev lights in display order (filled from both ends)
		public int[] GroupLeft = new int[0];      // spotter left + flags
		public int[] GroupRight = new int[0];     // spotter right + flags
		public int[] GroupCentre = new int[0];    // flags only
		public int[] Buttons = new int[0];
		public Rgb[] ButtonColours = new Rgb[0];
		public int PitButton = -1;                // flashes with the pit limiter
		public double LeftAuraAt = 0.2, RightAuraAt = 0.8, CentreAuraAt = 0.5; // where groups sample the Aura

		public static readonly WheelLayout SavuPro = new WheelLayout
		{
			ProductId = "savu_pro", Name = "Savu Pro", LedCount = 45,
			// left wing bottom->top, top bar left->right, right wing top->bottom
			Rev = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 },
			GroupLeft = new[] { 36, 37, 38, 39 },     // top-left encoder ring
			GroupRight = new[] { 40, 41, 43, 44 },    // top-right encoder ring
			GroupCentre = new[] { 32, 33, 34, 35 },   // centre encoder ring
			// Button LEDs by position (docs/savu_pro_buttons.svg); ButtonColours is in the same order as Buttons.
			//   upper-left wing, outer -> inner: 24 25 26     upper-right wing, inner -> outer: 21 22 23
			//   lower-left panel, top -> bottom: 27 28 31     lower-right panel, top -> bottom: 42 30 29
			Buttons = new[] { 24, 25, 26, 21, 22, 23, 27, 28, 29, 30, 31, 42 },
			ButtonColours = new[]
			{
				Rgb.Hex(0xFFFFFF), Rgb.Hex(0x00DCFF), Rgb.Hex(0x00FF60), Rgb.Hex(0xFF6400), Rgb.Hex(0xFF6400), Rgb.Hex(0xFF0000),
				Rgb.Hex(0x0060FF), Rgb.Hex(0xFFB000), Rgb.Hex(0xA000FF), Rgb.Hex(0x00FFC0), Rgb.Hex(0xA000FF), Rgb.Hex(0x0060FF),
			},
			PitButton = 23,                           // upper-right wing, outer: flashes with the pit limiter
		};

		public static readonly WheelLayout ValoGt23 = new WheelLayout
		{
			ProductId = "valo_gt-23", Name = "Valo GT-23", LedCount = 18,
			Rev = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 },   // top bar left->right
			GroupLeft = new[] { 12, 13, 14 },                         // left side (bottom->top)
			GroupRight = new[] { 15, 16, 17 },                        // right side (top->bottom)
			LeftAuraAt = 0.0, RightAuraAt = 1.0,
		};

		public static readonly WheelLayout[] All = { SavuPro, ValoGt23 };

		public static WheelLayout ForProduct(string productId)
		{
			foreach (var l in All) if (l.ProductId == productId) return l;
			return null;
		}
	}

	public sealed class WheelRenderer
	{
		public double RevStart = 0.65;      // fraction of redline where the bar starts filling
		public double GroupDimBrightness = 0.35;
		public double IdleButtonBrightness = 0.35;

		static readonly Rgb Off = new Rgb(0, 0, 0);
		static readonly Rgb Green = Rgb.Hex(0x00FF00), Yellow = Rgb.Hex(0xFFC800), Red = Rgb.Hex(0xFF0000);
		static readonly Rgb ShiftBlue = Rgb.Hex(0x0040FF), Amber = Rgb.Hex(0xFF5000), White = Rgb.Hex(0xFFFFFF);

		readonly AuraRenderer aura = new AuraRenderer();
		readonly Dictionary<int, byte[]> auraBuffers = new Dictionary<int, byte[]>();

		public void CheckAuraChanges() { aura.CheckForChanges(); }

		public void Render(WheelLayout w, GameState s, double now, Rgb[] leds)
		{
			for (int i = 0; i < leds.Length; i++) leds[i] = Off;
			bool fast = Math.Floor(now * 8) % 2 == 0;   // 4 Hz flash
			bool slow = Math.Floor(now * 2) % 2 == 0;   // 1 Hz flash

			// Aura effect along the rev bar (groups sample it, dimmed).
			int n = w.Rev.Length;
			byte[] auraRgb;
			if (!auraBuffers.TryGetValue(n, out auraRgb)) { auraRgb = new byte[n * 3]; auraBuffers[n] = auraRgb; }
			aura.Render(n, now, 1.0, auraRgb);

			if (!s.GameRunning)
			{
				lastEngine = s.EngineStarted;
				for (int i = 0; i < n; i++) leds[w.Rev[i]] = AuraAt(auraRgb, i);
				PaintGroupsAura(w, leds, auraRgb, 1.0);
				PaintButtons(w, leds, IdleButtonBrightness, s, fast);
				return;
			}

			// Engine start: white sweep from both ends of the rev bar to the centre, then a cyan flash.
			if (s.EngineStarted && !lastEngine) startAt = now;
			lastEngine = s.EngineStarted;
			double sinceStart = now - startAt;
			if (sinceStart >= 0 && sinceStart < StartSweepS + StartFlashS)
			{
				int halfN = (n + 1) / 2;
				bool flash = sinceStart >= StartSweepS;
				double reach = sinceStart / StartSweepS * halfN;
				for (int i = 0; i < n; i++)
					if (flash || Math.Min(i, n - 1 - i) <= reach) leds[w.Rev[i]] = flash ? Cyan : White;
				Rgb groupColour = flash ? Cyan : White;
				Paint(leds, w.GroupLeft, groupColour); Paint(leds, w.GroupRight, groupColour); Paint(leds, w.GroupCentre, groupColour);
				PaintButtons(w, leds, 1.0, s, fast);
				return;
			}

			// Pit limiter on: rev bar halves alternate blue / orange (instead of revs).
			if (s.PitLimiter)
			{
				for (int i = 0; i < n; i++) leds[w.Rev[i]] = (i < n / 2) == fast ? ShiftBlue : Orange;
			}
			// The car's own pattern: direction, colours and progression copied from its dash.
			else if (s.Rev != null && s.Rev.Rpm.Length > 0)
			{
				bool flashing = !s.TopGear && s.Rev.Blink > 0 && s.Rpm >= s.Rev.Blink;
				bool phase = (long)(now * 1000 / Math.Max(50, s.Rev.Ms)) % 2 == 0;
				for (int i = 0; i < n; i++)
				{
					double thr;
					Rgb c;
					s.Rev.At(i, n, out thr, out c);
					if (thr <= 0) continue;
					if (flashing) { if (phase) leds[w.Rev[i]] = s.Rev.HasBlinkCol ? s.Rev.BlinkCol : c; continue; }
					if (s.Rpm >= thr) leds[w.Rev[i]] = c;
				}
			}
			// Rev bar: fills from both ends toward the centre.
			else if (s.Redline > 0)
			{
				bool shift = !s.TopGear && s.Rpm >= s.Redline;
				// Sweep like the car's own lights: first light -> all lit, flash at the blink point (Redline).
				double from = s.RevStartRpm > 0 && s.RevStartRpm < s.Redline ? s.RevStartRpm : s.Redline * RevStart;
				double full = s.RevFullRpm > from ? Math.Min(s.RevFullRpm, s.Redline) : s.Redline;
				double level = full > from ? (s.Rpm - from) / (full - from) : 0;
				int half = (n + 1) / 2;
				for (int i = 0; i < n; i++)
				{
					int step = Math.Min(i, n - 1 - i);      // 0 at each end, highest in the centre
					if (shift) { leds[w.Rev[i]] = fast ? ShiftBlue : Off; continue; }
					if (level <= 0 || step >= level * half) continue;
					double frac = (double)step / half;
					leds[w.Rev[i]] = frac < 0.45 ? Green : frac < 0.75 ? Yellow : Red;
				}
			}

			// Groups: flag on all of them, spotter on the side groups, otherwise dim Aura.
			PaintGroupsAura(w, leds, auraRgb, GroupDimBrightness);
			if (s.Flag != Flag.None)
			{
				Rgb flag = FlagColour(s.Flag, fast, slow);
				Paint(leds, w.GroupLeft, flag); Paint(leds, w.GroupRight, flag); Paint(leds, w.GroupCentre, flag);
			}
			if (s.CarLeft) Paint(leds, w.GroupLeft, Amber);
			if (s.CarRight) Paint(leds, w.GroupRight, Amber);

			// Pit lane beats spotter and flags: blue pulse; orange if moving without the limiter;
			// red if over the track's pit speed limit.
			if (s.InPitLane)
			{
				Rgb pit;
				if (s.PitLimitKmh > 0 && s.SpeedKmh > s.PitLimitKmh + 0.5) pit = Math.Floor(now * 8) % 2 == 0 ? Red : Off;
				else if (!s.PitLimiter && s.SpeedKmh > 5) pit = Math.Floor(now * 5) % 2 == 0 ? Orange : Off;
				else pit = slow ? ShiftBlue : ShiftBlue.Scale(0.25);
				Paint(leds, w.GroupLeft, pit); Paint(leds, w.GroupRight, pit); Paint(leds, w.GroupCentre, pit);
			}

			PaintButtons(w, leds, 1.0, s, fast);
		}

		const double StartSweepS = 1.0, StartFlashS = 0.4;
		static readonly Rgb Cyan = Rgb.Hex(0x00DCFF), Orange = Rgb.Hex(0xFF6400);
		bool lastEngine = true;          // no animation if the engine is already running when we start
		double startAt = double.MinValue;

		// Aura's dim colours (Starry Night's purple background, 76/255) look fine on the PC's fans but
		// barely light the wheel's LEDs (seen 2026-12-12): lift the low end, full brightness unchanged.
		static Rgb AuraAt(byte[] rgb, int i) { return new Rgb(Lift(rgb[i * 3]), Lift(rgb[i * 3 + 1]), Lift(rgb[i * 3 + 2])); }

		static readonly byte[] LiftTable = BuildLift();
		static byte[] BuildLift()
		{
			var t = new byte[256];
			for (int v = 0; v < 256; v++) t[v] = (byte)Math.Round(255 * Math.Sqrt(v / 255.0));
			return t;
		}
		static byte Lift(byte v) { return LiftTable[v]; }

		static Rgb AuraAtFraction(byte[] rgb, double f)
		{
			int n = rgb.Length / 3;
			return AuraAt(rgb, Math.Max(0, Math.Min(n - 1, (int)Math.Round(f * (n - 1)))));
		}

		void PaintGroupsAura(WheelLayout w, Rgb[] leds, byte[] auraRgb, double brightness)
		{
			Paint(leds, w.GroupLeft, AuraAtFraction(auraRgb, w.LeftAuraAt).Scale(brightness));
			Paint(leds, w.GroupCentre, AuraAtFraction(auraRgb, w.CentreAuraAt).Scale(brightness));
			Paint(leds, w.GroupRight, AuraAtFraction(auraRgb, w.RightAuraAt).Scale(brightness));
		}

		static void PaintButtons(WheelLayout w, Rgb[] leds, double brightness, GameState s, bool fast)
		{
			for (int b = 0; b < w.Buttons.Length; b++) leds[w.Buttons[b]] = w.ButtonColours[b].Scale(brightness);
			if (w.PitButton >= 0 && s.GameRunning && s.PitLimiter) leds[w.PitButton] = fast ? Red : Off;
		}

		static void Paint(Rgb[] leds, int[] which, Rgb c) { foreach (int i in which) leds[i] = c; }

		static Rgb FlagColour(Flag f, bool fast, bool slow)
		{
			switch (f)
			{
				case Flag.Green: return Green;
				case Flag.Yellow: return slow ? Yellow : Off;
				case Flag.FullCourseYellow: return fast ? Yellow : Off;
				case Flag.Blue: return fast ? ShiftBlue : Off;
				case Flag.White: return White;
				case Flag.Black: return slow ? White : Off;
				case Flag.Checkered: return slow ? White : Off;
				case Flag.Red: return fast ? Red : Off;
				case Flag.Orange: return slow ? Rgb.Hex(0xFF6400) : Off;
				default: return Off;
			}
		}
	}
}

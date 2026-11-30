// Runs the wheel effects on whichever supported Simucube wheel is attached (Savu Pro or Valo GT-23)
// with fake game data, before installing into SimHub:
//   idle (Aura), engine start, rev sweep to a shift, top gear, pit lane / no limiter / speeding /
//   limiter, spotter left and right, then flags. Prints each phase; releases the LEDs at the end.
// Run from the SimHub folder (scap_wrapper.dll); build with /platform:x86.
using System;
using System.Diagnostics;
using System.Threading;
using AuraFxEngine;
using SavuLeds;

static class SavuDemo
{
	static int Main()
	{
		using (var dev = new ScapDevice(WheelLayout.SavuPro.ProductId, WheelLayout.ValoGt23.ProductId))
		{
			if (!dev.Connect()) { Console.WriteLine(dev.Status); return 1; }
			Console.WriteLine(dev.Status);
			var layout = WheelLayout.ForProduct(dev.ProductId);
			var renderer = new WheelRenderer();
			var leds = new Rgb[layout.LedCount];
			var s = new GameState { Redline = 8000, PitLimitKmh = 80 };
			var clock = Stopwatch.StartNew();
			int sends = 0;
			double renderMs = 0;

			Action<string, double, Action<double>> phase = (name, seconds, update) =>
			{
				Console.WriteLine("{0,6:N1}s  {1}", clock.Elapsed.TotalSeconds, name);
				var start = clock.Elapsed.TotalSeconds;
				while (clock.Elapsed.TotalSeconds < start + seconds)
				{
					update((clock.Elapsed.TotalSeconds - start) / seconds);
					var t0 = clock.Elapsed.TotalMilliseconds;
					renderer.Render(layout, s, Clock.NowSeconds(), leds);
					renderMs += clock.Elapsed.TotalMilliseconds - t0;
					if (!dev.Send(leds)) { Console.WriteLine("send failed: " + dev.Status); return; }
					sends++;
					Thread.Sleep(16);
				}
			};

			phase("idle: Aura effect", 4, p => { s.GameRunning = false; s.EngineStarted = false; });
			phase("engine start: white sweep to the centre, then cyan flash", 2.5, p => { s.GameRunning = true; s.EngineStarted = true; s.Rpm = 900; });
			phase("rev sweep 3000 -> 8000 rpm (fills from both ends, then blue shift flash)", 6, p => { s.Rpm = 3000 + p * 5200; });
			phase("top gear at redline: full bar, no shift flash", 3, p => { s.TopGear = true; s.Rpm = 8100; });
			phase("pit lane, stopped: side groups pulse blue", 3, p => { s.TopGear = false; s.Rpm = 2000; s.InPitLane = true; s.SpeedKmh = 0; });
			phase("pit lane, 40 km/h, limiter OFF: sides flash orange", 3, p => { s.SpeedKmh = 40; });
			phase("pit lane, limiter ON: rev bar blue/orange halves", 3, p => { s.PitLimiter = true; s.SpeedKmh = 79; });
			phase("pit lane, 85 km/h in an 80 zone: sides flash red", 3, p => { s.SpeedKmh = 85; });
			phase("car left: left group amber", 2, p => { s.InPitLane = false; s.PitLimiter = false; s.SpeedKmh = 150; s.CarLeft = true; });
			phase("car right: right group amber", 2, p => { s.CarLeft = false; s.CarRight = true; });
			s.CarRight = false;
			foreach (Flag f in new[] { Flag.Green, Flag.Yellow, Flag.Blue, Flag.White, Flag.Checkered, Flag.Red })
			{
				Flag flag = f;
				phase("flag " + flag + " on the side groups", 2.5, p => { s.Flag = flag; });
			}
			s.Flag = Flag.None;
			Console.WriteLine("done on {0}: {1} frames, render {2:N3} ms per frame", layout.Name, sends, renderMs / Math.Max(1, sends));
		}
		Console.WriteLine("LEDs released.");
		return 0;
	}
}

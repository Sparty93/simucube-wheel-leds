// Offline. No Tuner process, hardware, SimHub or process control required.
using System;
using System.Diagnostics;
using SavuLeds;

class TestTunerGuard
{
	static int checks;
	static void Check(bool ok, string what)
	{
		if (!ok) throw new Exception(what);
		checks++;
	}

	static void Main()
	{
		var g = new TunerGuard();
		long t = Stopwatch.Frequency * 10;
		Func<bool> clear = () => false;
		Check(!g.Allows(t, clear), "no data at startup");
		g.Observe(true, t);
		Check(!g.Allows(t, clear), "game running with no on-track telemetry");
		g.Observe(false, t);
		Check(!g.Allows(t, () => true), "idle reported while simulator still open");
		Check(!g.Allows(t, () => { throw new Exception(); }), "process lookup failed");
		Check(!g.Allows(t + 5 * Stopwatch.Frequency, clear), "stale idle");
		Check(g.Allows(t, clear), "fresh idle permits a swap");
		Check(!g.Allows(t, () => { g.Observe(true, t); return false; }), "game started during process check");
		foreach (var sim in new [] { "iRacingSim64DX11", "AssettoCorsaEVO", "acr", "AMS2AVX", "Le Mans Ultimate" })
			Check(Array.IndexOf(TunerGuard.Simulators, sim) >= 0, "missing " + sim);
		// Use this disposable test process as the simulated game. No real game is launched.
		using (var self = Process.GetCurrentProcess())
		{
			for (int i = 0; i < TunerGuard.Simulators.Length; i++) TunerGuard.Simulators[i] = "absent-" + self.Id;
			Check(!TunerGuard.SimulatorOpen(), "clear process scan");
			TunerGuard.Simulators[0] = self.ProcessName.ToUpperInvariant();
			Check(TunerGuard.SimulatorOpen(), "live process detected, case insensitive");
		}
		Console.WriteLine("Tuner guard: " + checks + " checks passed");
	}
}

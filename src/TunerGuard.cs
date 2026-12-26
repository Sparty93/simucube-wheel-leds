using System;
using System.Diagnostics;
using System.Threading;

namespace SavuLeds
{
	// DataUpdate only publishes a timestamp. Process checks happen on the worker,
	// only at the point of taking a restart action, never on every frame.
	internal sealed class TunerGuard
	{
		long idleSinceSample = -1;
		internal static readonly string[] Simulators = {
			"iRacingSim64DX11", "iRacingSim64DX11_dev", "AssettoCorsaEVO", "acr",
			"AMS2", "AMS2AVX", "Le Mans Ultimate", "LeMansUltimate", "rFactor2",
			"acs", "acs_x86", "AC2-Win64-Shipping", "FlightSimulator", "FlightSimulator2024"
		};

		internal void Observe(bool gameRunning, long now)
		{
			Interlocked.Exchange(ref idleSinceSample, gameRunning ? -1 : now);
		}

		internal static bool SimulatorOpen()
		{
			var processes = Process.GetProcesses();
			try
			{
				if (processes.Length == 0) return true;
				foreach (var p in processes)
				{
					string name = p.ProcessName;
					foreach (string sim in Simulators)
						if (string.Equals(name, sim, StringComparison.OrdinalIgnoreCase)) return true;
				}
				return false;
			}
			finally { foreach (var p in processes) p.Dispose(); }
		}

		internal bool Allows(long now, Func<bool> simulatorOpen)
		{
			long idle = Interlocked.Read(ref idleSinceSample);
			if (idle < 0 || now < idle || now - idle >= 5 * Stopwatch.Frequency) return false;
			try { return !simulatorOpen() && Interlocked.Read(ref idleSinceSample) >= 0; }
			catch (Exception) { return false; }
		}
	}
}

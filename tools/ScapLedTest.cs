// SC-API LED mapping tool: takes the wheel's LEDs, shows a test pattern, then releases them.
//   ScapLedTest.exe <productId> gradient [seconds]   LED 0 red ... last LED violet (rainbow by index)
//   ScapLedTest.exe <productId> single <index> [seconds]   one LED white, the rest dim blue
//   ScapLedTest.exe <productId> groups [seconds]   every 5th LED white (0, 5, 10, ...), the rest dim
//   ScapLedTest.exe <productId> palette <start> [seconds]   LEDs start..start+7 red, orange, yellow,
//                                                           green, cyan, blue, purple, white; rest off
//   ScapLedTest.exe <productId> colors <spec> [seconds]   spec "0-3:FF0000,23:00FF00" (rest off)
//   ScapLedTest.exe <productId> sequence [seconds]   palette blocks 23, 31, 39 for 30 s each, repeating;
//                                                    1/2/3 white LEDs at the left of the top bar = block
// Build with /platform:x86 (SimHub's scap_wrapper.dll is 32-bit).
using System;
using System.Runtime.InteropServices;
using System.Threading;

static class ScapLedTest
{
	const string Dll = @"C:\Program Files (x86)\SimHub\scap_wrapper.dll";

	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	struct Rgb { public byte R, G, B; }

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	delegate void EnumDeviceCallback(IntPtr uid, IntPtr manufacturerId, IntPtr manufacturerName, IntPtr productId,
		IntPtr productName, int hasScreen, ushort screenWidth, ushort screenHeight, int pixelFormat, int ledCount, IntPtr userData);

	[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int SCAP_Device_Enumerate(EnumDeviceCallback cb, IntPtr ud, int timeoutMs);
	[DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)] static extern int SCAP_Device_OpenEx(out IntPtr handle, string uid, string displayName, int timeoutMs, int enableLedControl);
	[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int SCAP_Device_LedCount(IntPtr handle);
	[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int SCAP_Device_UpdateLeds(IntPtr handle, Rgb[] colors, int count);
	[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int SCAP_Device_ReleaseLeds(IntPtr handle);
	[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void SCAP_Device_Close(IntPtr handle);

	// Eight easily told-apart colours for "palette <start>": LEDs start..start+7, everything else off.
	static readonly Rgb[] Palette =
	{
		new Rgb { R = 255 },                   // red
		new Rgb { R = 255, G = 100 },          // orange
		new Rgb { R = 255, G = 255 },          // yellow
		new Rgb { G = 255 },                   // green
		new Rgb { G = 255, B = 255 },          // cyan
		new Rgb { B = 255 },                   // blue
		new Rgb { R = 160, B = 255 },          // purple
		new Rgb { R = 255, G = 255, B = 255 }, // white
	};

	static Rgb Hue(double h, double v)
	{
		h = (h % 1 + 1) % 1 * 6;
		int i = (int)h; double f = h - i, q = 1 - f;
		double r, g, b;
		switch (i)
		{
			case 0: r = 1; g = f; b = 0; break;
			case 1: r = q; g = 1; b = 0; break;
			case 2: r = 0; g = 1; b = f; break;
			case 3: r = 0; g = q; b = 1; break;
			case 4: r = f; g = 0; b = 1; break;
			default: r = 1; g = 0; b = q; break;
		}
		return new Rgb { R = (byte)(r * v * 255), G = (byte)(g * v * 255), B = (byte)(b * v * 255) };
	}

	static int Main(string[] args)
	{
		string product = args.Length > 0 ? args[0] : "savu_pro";
		string mode = args.Length > 1 ? args[1] : "gradient";
		bool hasIndex = mode == "single" || mode == "palette" || mode == "colors";
		int index = hasIndex && mode != "colors" && args.Length > 2 ? int.Parse(args[2]) : 0;
		int secondsArg = hasIndex ? 3 : 2;
		int seconds = args.Length > secondsArg ? int.Parse(args[secondsArg]) : 120;

		string uid = null; int leds = 0;
		EnumDeviceCallback cb = (u, mid, mn, pid, pn, hs, w, h, fmt, lc, ud) =>
		{
			if (Marshal.PtrToStringAnsi(pid) == product) { uid = Marshal.PtrToStringAnsi(u); leds = lc; }
		};
		SCAP_Device_Enumerate(cb, IntPtr.Zero, 3000);
		GC.KeepAlive(cb);
		if (uid == null) { Console.WriteLine("No device with product id " + product); return 1; }

		IntPtr handle;
		int r = SCAP_Device_OpenEx(out handle, uid, "LED mapper", 3000, 1);
		if (r != 0) { Console.WriteLine("Open failed: " + r); return 1; }
		try
		{
			int count = SCAP_Device_LedCount(handle);
			if (count <= 0) count = leds;
			Console.WriteLine("{0} ({1}): {2} LEDs, mode {3}, {4} s", product, uid, count, mode, seconds);

			var colors = new Rgb[count];
			for (int i = 0; i < count; i++)
			{
				if (mode == "gradient") colors[i] = Hue(0.83 * i / Math.Max(1, count - 1), 1);
				else if (mode == "single") colors[i] = i == index ? new Rgb { R = 255, G = 255, B = 255 } : new Rgb { B = 25 };
				else if (mode == "palette") colors[i] = i >= index && i < index + Palette.Length ? Palette[i - index] : new Rgb();
				else if (mode == "colors") colors[i] = new Rgb(); // filled from the spec below
				else colors[i] = i % 5 == 0 ? new Rgb { R = 255, G = 255, B = 255 } : new Rgb { R = 10, G = 10, B = 10 };
			}
			if (mode == "colors")
			{
				// spec: "0-3:FF0000,4-18:FFFF00,23:FF0000" (index or range, hex RGB)
				foreach (var part in args[2].Split(','))
				{
					var kv = part.Split(':');
					var range = kv[0].Split('-');
					int a = int.Parse(range[0]), b = range.Length > 1 ? int.Parse(range[1]) : a;
					int rgb = Convert.ToInt32(kv[1], 16);
					for (int i = a; i <= b && i < count; i++)
						colors[i] = new Rgb { R = (byte)(rgb >> 16), G = (byte)(rgb >> 8), B = (byte)rgb };
				}
			}
			var stop = DateTime.UtcNow.AddSeconds(seconds);
			var started = DateTime.UtcNow;
			while (DateTime.UtcNow < stop)
			{
				if (mode == "sequence")
				{
					// Cycle palette blocks every 30 s; the first <block number> LEDs of the top bar
					// (index 4 onward) light white so each photo shows which block it is.
					int[] starts = { 23, 31, 39 };
					int block = (int)((DateTime.UtcNow - started).TotalSeconds / 30) % starts.Length;
					for (int i = 0; i < count; i++)
					{
						int k = i - starts[block];
						colors[i] = k >= 0 && k < Palette.Length ? Palette[k] : new Rgb();
					}
					for (int b = 0; b <= block; b++) colors[4 + b] = new Rgb { R = 255, G = 255, B = 255 };
				}
				r = SCAP_Device_UpdateLeds(handle, colors, count); // refresh in case anything else writes
				if (r != 0) Console.WriteLine("UpdateLeds: " + r);
				Thread.Sleep(200);
			}
		}
		finally
		{
			SCAP_Device_ReleaseLeds(handle);
			SCAP_Device_Close(handle);
			Console.WriteLine("LEDs released.");
		}
		return 0;
	}
}

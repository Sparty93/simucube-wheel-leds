// Drives the LEDs of one Simucube SC-API device: the first attached one from a list of product ids
// (e.g. "savu_pro", "valo_gt-23").
// Uses SimHub's own scap_wrapper.dll (32-bit), the same library SimHub's Simucube bridge uses.
// Connect() is slow (device enumeration, up to a few seconds), so call it off the game thread.
using System;
using System.Runtime.InteropServices;

namespace SavuLeds
{
	public sealed class ScapDevice : IDisposable
	{
		const string Dll = "scap_wrapper.dll";

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		delegate void EnumDeviceCallback(IntPtr uid, IntPtr manufacturerId, IntPtr manufacturerName, IntPtr productId,
			IntPtr productName, int hasScreen, ushort screenWidth, ushort screenHeight, int pixelFormat, int ledCount, IntPtr userData);

		[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int SCAP_Device_Enumerate(EnumDeviceCallback cb, IntPtr ud, int timeoutMs);
		[DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)] static extern int SCAP_Device_OpenEx(out IntPtr handle, string uid, string displayName, int timeoutMs, int enableLedControl);
		[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int SCAP_Device_IsConnected(IntPtr handle);
		[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int SCAP_Device_UpdateLeds(IntPtr handle, Rgb[] colors, int count);
		[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int SCAP_Device_ReleaseLeds(IntPtr handle);
		[DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void SCAP_Device_Close(IntPtr handle);

		readonly string[] productIds;
		IntPtr handle = IntPtr.Zero;

		public string Uid { get; private set; }
		public string ProductId { get; private set; }   // which of the wanted products is connected
		public string Status { get; private set; }
		public bool IsOpen { get { return handle != IntPtr.Zero; } }
		public void SetStatus(string s) { if (handle == IntPtr.Zero) Status = s; }

		// Connects to the first attached device whose product id is in productIds.
		public ScapDevice(params string[] productIds)
		{
			this.productIds = productIds;
			Status = "not connected";
		}

		public bool Connect()
		{
			Close();
			string uid = null, product = null;
			EnumDeviceCallback cb = (u, mid, mn, pid, pn, hs, w, ht, fmt, lc, ud) =>
			{
				string p = Marshal.PtrToStringAnsi(pid);
				if (uid == null && Array.IndexOf(productIds, p) >= 0) { uid = Marshal.PtrToStringAnsi(u); product = p; }
			};
			int r = SCAP_Device_Enumerate(cb, IntPtr.Zero, 3000);
			GC.KeepAlive(cb);
			if (uid == null) { Status = r == 0 || r == -4 ? "no supported wheel attached (" + string.Join(", ", productIds) + ")" : "enumerate failed: " + r; return false; }
			ProductId = product;

			IntPtr h;
			r = SCAP_Device_OpenEx(out h, uid, "SimHub SavuLeds", 3000, 1);
			if (r != 0) { Status = "open failed: " + r; return false; }
			handle = h;
			Uid = uid;
			Status = "connected: " + product + " (" + uid + ")";
			return true;
		}

		// Product id of the first wanted wheel currently attached, or null. SC-API keeps accepting
		// updates on an open handle after a wheel swap, so callers poll this to notice the change.
		public string AttachedProduct() { string uid; return Attached(out uid); }

		// Uid of the first wanted wheel currently attached, or null.
		public string AttachedUid() { string uid; Attached(out uid); return uid; }

		string Attached(out string uid)
		{
			string found = null, foundUid = null;
			EnumDeviceCallback cb = (u, mid, mn, pid, pn, hs, w, ht, fmt, lc, ud) =>
			{
				string p = Marshal.PtrToStringAnsi(pid);
				if (found == null && Array.IndexOf(productIds, p) >= 0) { found = p; foundUid = Marshal.PtrToStringAnsi(u); }
			};
			SCAP_Device_Enumerate(cb, IntPtr.Zero, 1000);
			GC.KeepAlive(cb);
			uid = foundUid;
			return found;
		}

		// False when SC-API reports the open handle is no longer connected (wheel slept or reconnected).
		public bool StillConnected()
		{
			return handle != IntPtr.Zero && SCAP_Device_IsConnected(handle) != 0;
		}

		// Returns false if the device went away; call Connect() again later.
		public bool Send(Rgb[] leds)
		{
			if (handle == IntPtr.Zero) return false;
			int r = SCAP_Device_UpdateLeds(handle, leds, leds.Length);
			if (r == 0) return true;
			Status = "update failed: " + r;
			Close();
			return false;
		}

		public void Close()
		{
			if (handle == IntPtr.Zero) return;
			try { SCAP_Device_ReleaseLeds(handle); } catch (Exception) { }
			try { SCAP_Device_Close(handle); } catch (Exception) { }
			handle = IntPtr.Zero;
			Status = "not connected";
		}

		public void Dispose() { Close(); }
	}
}

// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace DisplayPresetManager
{
	internal static class Native
	{
		[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
		private struct DisplayDevice
		{
			public int Size;
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
			public int Flags;
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
		}
		[StructLayout(LayoutKind.Sequential)] private struct Luid { public uint Low; public int High; }
		[StructLayout(LayoutKind.Sequential)] private struct SourcePath { public Luid Adapter; public uint Id, Mode, Flags; }
		[StructLayout(LayoutKind.Sequential)] private struct Rational { public uint Numerator, Denominator; }
		[StructLayout(LayoutKind.Sequential)] private struct TargetPath
		{
			public Luid Adapter;
			public uint Id, Mode, Technology, Rotation, Scaling;
			public Rational Refresh;
			public uint Scanline;
			public int Available;
			public uint Flags;
		}
		[StructLayout(LayoutKind.Sequential)] private struct DisplayPath { public SourcePath Source; public TargetPath Target; public uint Flags; }
		// DISPLAYCONFIG_MODE_INFO has a 16-byte header and a 48-byte union.
		[StructLayout(LayoutKind.Explicit, Size = 64)] private struct ModeInfo { [FieldOffset(0)] public uint Type; }
		[StructLayout(LayoutKind.Sequential)] private struct InfoHeader { public uint Type, Size; public Luid Adapter; public uint Id; }
		[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct SourceName
		{
			public InfoHeader Header;
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
		}
		[StructLayout(LayoutKind.Sequential)] private struct AdvancedColor
		{
			public InfoHeader Header;
			public uint Flags, Encoding, BitsPerChannel;
		}
		[DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
		[DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] DisplayPath[] paths, ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topology);
		[DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] private static extern int GetSourceName(ref SourceName source);
		[DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] private static extern int GetAdvancedColor(ref AdvancedColor color);
		[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool EnumDisplayDevicesW(string device, uint index, ref DisplayDevice result, uint flags);
		[DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
		private static extern IntPtr CreateDCW(string driver, string device, string port, IntPtr mode);
		[DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr context);
		[DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetDeviceGammaRamp(IntPtr context, [Out, MarshalAs(UnmanagedType.LPArray, SizeConst = 768)] ushort[] ramp);
		[DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool SetDeviceGammaRamp(IntPtr context, [In, MarshalAs(UnmanagedType.LPArray, SizeConst = 768)] ushort[] ramp);
		[DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
		[DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool UnregisterHotKey(IntPtr window, int id);

		internal sealed class Target
		{
			public string Name, Description, Identity, ColorState;
			public bool Primary;
			public override string ToString() { return Description + " (" + Name.Replace(@"\\.\", "") + ")" + (Primary ? " • Primary" : "") + (ColorState != "SDR" ? " • " + ColorState : ""); }
		}

		// Querying active display paths is read-only. Unknown does not imply SDR.
		private static Dictionary<string, string> ReadColorStates()
		{
			Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			try
			{
				if (Marshal.SizeOf(typeof(DisplayPath)) != 72 || Marshal.SizeOf(typeof(ModeInfo)) != 64 || Marshal.SizeOf(typeof(AdvancedColor)) != 32 || Marshal.SizeOf(typeof(SourceName)) != 84) return result;
				for (int attempt = 0; attempt < 3; attempt++)
				{
					uint pathCount, modeCount;
					if (GetDisplayConfigBufferSizes(2, out pathCount, out modeCount) != 0 || pathCount > 256 || modeCount > 1024 || pathCount == 0) return result;
					DisplayPath[] paths = new DisplayPath[pathCount];
					ModeInfo[] modes = new ModeInfo[modeCount];
					int status = QueryDisplayConfig(2, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
					if (status == 122) continue;
					if (status != 0) return result;
					for (int index = 0; index < pathCount; index++)
					{
						DisplayPath path = paths[index];
						SourceName source = new SourceName();
						source.Header = new InfoHeader { Type = 1, Size = (uint)Marshal.SizeOf(typeof(SourceName)), Adapter = path.Source.Adapter, Id = path.Source.Id };
						if (GetSourceName(ref source) != 0 || string.IsNullOrEmpty(source.Name)) continue;
						AdvancedColor color = new AdvancedColor();
						color.Header = new InfoHeader { Type = 9, Size = (uint)Marshal.SizeOf(typeof(AdvancedColor)), Adapter = path.Target.Adapter, Id = path.Target.Id };
						string state = GetAdvancedColor(ref color) == 0 ? ((color.Flags & 2) != 0 ? "Advanced color / HDR" : "SDR") : "Color mode unknown";
						string previous;
						// Mirrored outputs aren't adjusted even if they look like one GDI screen.
						if (result.TryGetValue(source.Name, out previous)) state = "Mirrored/ambiguous";
						result[source.Name] = state;
					}
					return result;
				}
			}
			catch (EntryPointNotFoundException) { }
			catch (DllNotFoundException) { }
			catch (MarshalDirectiveException error) { Storage.Log("Color-mode query unavailable: " + error.Message,LogLevel.Warning); }
			return result;
		}

		internal static List<Target> FindTargets()
		{
			List<Target> result = new List<Target>();
			Dictionary<string, string> colorStates = ReadColorStates();
			foreach (Screen screen in Screen.AllScreens)
			{
				List<DisplayDevice> monitors = new List<DisplayDevice>();
				for (uint index = 0; index < 64; index++)
				{
					DisplayDevice monitor = new DisplayDevice();
					monitor.Size = Marshal.SizeOf(typeof(DisplayDevice));
					if (!EnumDisplayDevicesW(screen.DeviceName, index, ref monitor, 1)) break;
					if ((monitor.Flags & 1) != 0) monitors.Add(monitor);
				}
				if (monitors.Count != 1 || string.IsNullOrWhiteSpace(monitors[0].DeviceId)) continue;
				string identity;
				using (SHA256 hash = SHA256.Create())
					identity = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(monitors[0].DeviceId.ToUpperInvariant()))).Replace("-", "").ToLowerInvariant();
				string state;
				if (!colorStates.TryGetValue(screen.DeviceName, out state)) state = "Color mode unknown";
				result.Add(new Target { Name = screen.DeviceName, Description = monitors[0].Description, Identity = identity, Primary = screen.Primary, ColorState = state });
			}
			// Duplicate interface identities are not unique physical targets.
			Dictionary<string, int> counts = new Dictionary<string, int>();
			foreach (Target target in result) { if (!counts.ContainsKey(target.Identity)) counts[target.Identity] = 0; counts[target.Identity]++; }
			result.RemoveAll(delegate(Target target) { return counts[target.Identity] != 1; });
			return result;
		}

		internal static Target Resolve(string identity)
		{
			foreach (Target target in FindTargets()) if (target.Identity == identity) return target;
			throw new InvalidOperationException("The selected physical display is not uniquely connected. Reconnect it or select another display.");
		}

		private static IntPtr Open(string identity, bool allowUnknown)
		{
			Target current = Resolve(identity);
			if (current.ColorState != "SDR" && !(allowUnknown && current.ColorState == "Color mode unknown"))
				throw new InvalidOperationException("The display is not in a verified compatible SDR mode: " + current.ColorState + ". Turn HDR/Advanced Color off before applying changes.");
			IntPtr context = CreateDCW("DISPLAY", current.Name, null, IntPtr.Zero);
			if (context == IntPtr.Zero) throw new InvalidOperationException("Windows could not open the display (CreateDCW failed).");
			return context;
		}

		internal static ushort[] Read(string identity, bool allowUnknown)
		{
			IntPtr context = Open(identity, allowUnknown);
			try
			{
				ushort[] ramp = new ushort[768];
				if (!GetDeviceGammaRamp(context, ramp)) throw new InvalidOperationException("The graphics driver did not provide a gamma ramp (GetDeviceGammaRamp failed).");
				return ramp;
			}
			finally { DeleteDC(context); }
		}

		internal static ushort[] WriteAndRead(string identity, ushort[] requested, bool allowUnknown)
		{
			Ramp.Validate(requested);
			IntPtr context = Open(identity, allowUnknown);
			try
			{
				if (!SetDeviceGammaRamp(context, requested)) throw new InvalidOperationException("Windows or the graphics driver rejected the adjustment (SetDeviceGammaRamp failed).");
			}
			finally { DeleteDC(context); }
			return Read(identity, allowUnknown);
		}
	}
}

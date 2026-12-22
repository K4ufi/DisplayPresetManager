// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DisplayPresetManager
{
	internal sealed class Adjustment
	{
		// Native brightness is stored in integer percentage points; imported
		// brightness is stored in exact 8-bit steps. Keep both representations.
		internal const int StandardBrightnessLimit=49, LegacyBrightnessLimit=125;
		internal const int ContrastLimit=82, GammaMinimum=50, GammaMaximum=600;
		public readonly int Brightness, Contrast, GammaPercent;
		internal readonly bool RivaTunerCurve;
		public Adjustment(int brightness, int contrast, int gammaPercent, bool rivaTunerCurve=false)
		{
			int brightnessLimit=rivaTunerCurve?LegacyBrightnessLimit:StandardBrightnessLimit;
			if (brightness < -brightnessLimit || brightness > brightnessLimit || contrast < -ContrastLimit || contrast > ContrastLimit ||
				gammaPercent < GammaMinimum || gammaPercent > GammaMaximum)
				throw new ArgumentOutOfRangeException("adjustment", "Adjustment is outside the supported limits.");
			Brightness = brightness; Contrast = contrast; GammaPercent = gammaPercent; RivaTunerCurve=rivaTunerCurve;
		}
		internal bool RequiresExtendedFormat
		{
			get { return !RivaTunerCurve && (Math.Abs(Brightness)>20 || Math.Abs(Contrast)>20 || GammaPercent<75 || GammaPercent>150); }
		}
		internal static string BrightnessText(int value,bool rivaTunerCurve,CultureInfo culture)
		{
			return (rivaTunerCurve?value*100.0/255.0:value).ToString("+0.##;-0.##;0",culture)+"%";
		}
		internal string BrightnessText(CultureInfo culture) { return BrightnessText(Brightness,RivaTunerCurve,culture); }
		internal double Normalize(double input)
		{
			double contrastFactor=1.0+Contrast/100.0;
			if(RivaTunerCurve)
			{
				double linear=(input-0.5)*contrastFactor+0.5+Brightness/255.0;
				return Math.Pow(Math.Max(0.0,Math.Min(1.0,linear)),100.0/GammaPercent);
			}
			double normalized=Math.Pow(input,100.0/GammaPercent);
			return (normalized-0.5)*contrastFactor+0.5+Brightness/100.0;
		}
		public bool Neutral { get { return Brightness == 0 && Contrast == 0 && GammaPercent == 100; } }
		public override string ToString()
		{
			return string.Format(CultureInfo.InvariantCulture, "Brightness {0} | Contrast {1:+0;-0;0}% | Gamma {2:F2}", BrightnessText(CultureInfo.InvariantCulture), Contrast, GammaPercent / 100.0);
		}
	}

	// A shared physical percentage scale, independent of the stored curve mode.
	// 51 positions are one percentage point, 20 are one legacy brightness step
	// (100/255 = 20/51 percent). Both conversions are exact for saved values.
	internal static class SliderScale
	{
		internal const int StandardBrightnessStep=51, LegacyBrightnessStep=20;
		internal const int BrightnessLimit=Adjustment.LegacyBrightnessLimit*LegacyBrightnessStep;
		internal static int BrightnessStep(bool legacy)
		{
			return legacy?LegacyBrightnessStep:StandardBrightnessStep;
		}
		internal static int BrightnessPosition(int value,bool legacy)
		{
			return value*BrightnessStep(legacy);
		}
		internal static int BrightnessValue(int position,bool legacy)
		{
			int limit=legacy?Adjustment.LegacyBrightnessLimit:Adjustment.StandardBrightnessLimit;
			int value=(int)Math.Round(position/(double)BrightnessStep(legacy),MidpointRounding.AwayFromZero);
			return Math.Max(-limit,Math.Min(limit,value));
		}
	}

	internal static class Ramp
	{
		// 16-bit words: red[256], green[256], blue[256]. Changes are composed
		// with the startup calibration, never with the last adjusted ramp.
		internal const int ReadbackTolerance = 384;
		internal static void Validate(ushort[] ramp)
		{
			if (ramp == null || ramp.Length != 768) throw new InvalidDataException("A gamma ramp must have exactly 768 values.");
			for (int channel = 0; channel < 3; channel++)
			{
				int offset = channel * 256;
				if (ramp[offset + 255] - ramp[offset] < 20000)
					throw new InvalidDataException("The reported gamma ramp has an unusually small tonal range. This test will not use it.");
				for (int index = 1; index < 256; index++)
					if (ramp[offset + index] < ramp[offset + index - 1])
						throw new InvalidDataException("The gamma ramp is not monotonic. This test will not use it.");
			}
		}

		internal static ushort[] Transform(ushort[] original, Adjustment adjustment)
		{
			Validate(original);
			if (adjustment.Neutral) return (ushort[])original.Clone();
			ushort[] result = new ushort[768];
			for (int channel = 0; channel < 3; channel++)
			{
				int offset = channel * 256;
				for (int index = 0; index < 256; index++)
				{
					double normalized = adjustment.Normalize(index / 255.0);
					double position = Math.Max(0.0, Math.Min(1.0, normalized)) * 255.0;
					int lower = (int)Math.Floor(position);
					int upper = Math.Min(255, lower + 1);
					double fraction = position - lower;
					result[offset + index] = (ushort)Math.Round(original[offset + lower] * (1.0 - fraction) + original[offset + upper] * fraction);
				}
			}
			Validate(result);
			return result;
		}

		internal static int MaxDifference(ushort[] first, ushort[] second)
		{
			if (first == null || second == null || first.Length != 768 || second.Length != 768)
				throw new ArgumentException("Cannot compare invalid gamma ramps.");
			int max = 0;
			for (int index = 0; index < 768; index++)
				max = Math.Max(max, Math.Abs((int)first[index] - second[index]));
			return max;
		}

		internal static string Encode(ushort[] ramp)
		{
			byte[] bytes = new byte[1536];
			Buffer.BlockCopy(ramp, 0, bytes, 0, bytes.Length);
			return Convert.ToBase64String(bytes);
		}

		internal static ushort[] Decode(string encoded)
		{
			byte[] bytes = Convert.FromBase64String(encoded);
			if (bytes.Length != 1536) throw new InvalidDataException("Recovery file does not contain a complete gamma ramp.");
			ushort[] ramp = new ushort[768];
			Buffer.BlockCopy(bytes, 0, ramp, 0, bytes.Length);
			Validate(ramp);
			return ramp;
		}
	}

}

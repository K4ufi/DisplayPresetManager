// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DisplayPresetManager
{
	internal sealed class DisplaySession
	{
		internal sealed class Baseline
		{
			public Native.Target Target;
			public ushort[] Original;
			public bool OwnsJournal, Blocked, AllowUnknown;
			public string ActiveName = "Original";
			public string ActiveId = "original";
		}
		internal sealed class Preview
		{
			public Baseline Display;
			public ushort[] Previous;
			public string PreviousName, PreviousId;
		}
		private readonly Dictionary<string, Baseline> baselines = new Dictionary<string, Baseline>();
		internal string StartupWarning { get; private set; }
		internal static string DescribeAdvancedColorExclusions(IEnumerable<string> excluded,int otherUnavailable)
		{
			List<string> names=excluded.ToList();
			List<string> warnings=new List<string>();
			if(names.Count>0)warnings.Add("HDR/Advanced Color excluded (HDR not supported): "+string.Join("; ",names.ToArray())+".");
			if(otherUnavailable>0)warnings.Add(otherUnavailable+(names.Count>0?" other":"")+" display(s) unavailable, ambiguous or incompatible with SDR.");
			return warnings.Count==0?"":string.Join(" ",warnings.ToArray())+" See diagnostic log.";
		}
		internal DisplaySession(bool allowUnknownColor)
		{
			List<string> excludedAdvancedColor=new List<string>();
			foreach (Native.Target target in Native.FindTargets())
			{
				if(target.ColorState=="Advanced color / HDR")
				{
					string label=target.Name.Replace(@"\\.\", "")+" ("+target.Description+")";
					excludedAdvancedColor.Add(label);
					Storage.Log("Display excluded: "+label+" | HDR/Advanced Color is enabled; SDR only.",LogLevel.Warning);
					continue;
				}
				try
				{
					bool allowUnknown = allowUnknownColor && target.ColorState == "Color mode unknown";
					ushort[] original = Native.Read(target.Identity, allowUnknown);
					Ramp.Validate(original);
					baselines.Add(target.Identity, new Baseline { Target = target, Original = original, AllowUnknown = allowUnknown });
					Storage.Log("Captured baseline for " + target.Name + " | " + target.Description);
				}
				catch (Exception error) { Storage.Log("Display skipped: " + target.Name + " | " + error.Message,LogLevel.Warning); }
			}
			int unavailable = Math.Max(0,System.Windows.Forms.Screen.AllScreens.Length-baselines.Count-excludedAdvancedColor.Count);
			StartupWarning=DescribeAdvancedColorExclusions(excludedAdvancedColor,unavailable);
			if (baselines.Count == 0) throw new InvalidOperationException("No compatible, independently identifiable SDR display could be read. Turn off HDR/Advanced Color and check the graphics driver. "+StartupWarning);
		}
		internal List<Native.Target> Connected()
		{
			List<Native.Target> result = Native.FindTargets().FindAll(delegate(Native.Target target) { return baselines.ContainsKey(target.Identity); });
			foreach (Native.Target target in result) baselines[target.Identity].Target = target;
			return result;
		}
		internal Baseline Resolve(string selectedId)
		{
			Native.Target target = null;
			foreach (Native.Target connected in Connected())
				if ((selectedId == "primary" && connected.Primary) || selectedId == connected.Identity) { target = connected; break; }
			if (target == null) throw new InvalidOperationException("The selected display was not available at startup or is disconnected. Reconnect it or restart the application to capture its original settings.");
			Baseline baseline = baselines[target.Identity];
			if (baseline.Blocked) throw new InvalidOperationException("This display requires recovery before more adjustments can be made. Restore Original or exit and recover.");
			return baseline;
		}
		internal string Status()
		{
			List<string> states = new List<string>();
			foreach (Baseline baseline in baselines.Values)
				states.Add(baseline.Target.Name.Replace(@"\\.\", "") + ": " + baseline.ActiveName + (baseline.Blocked ? " (recovery required)" : ""));
			return string.Join("  |  ", states.ToArray());
		}
		internal bool IsActive(string presetId)
		{
			foreach (Baseline baseline in baselines.Values) if (baseline.ActiveId == presetId && !baseline.Blocked) return true;
			return false;
		}
		internal bool AnyModified { get { foreach (Baseline baseline in baselines.Values) if (baseline.OwnsJournal) return true; return false; } }

		private void EnsureJournal(Baseline baseline)
		{
			if (baseline.Blocked) throw new InvalidOperationException("This display is blocked until recovery succeeds.");
			if (!baseline.OwnsJournal)
			{
				Recovery.Create(baseline.Target.Identity, baseline.Original);
				baseline.OwnsJournal = true;
			}
		}

		private void Write(Baseline baseline, ushort[] requested)
		{
			string identity = baseline.Target.Identity;
			ushort[] before = Native.Read(identity, baseline.AllowUnknown);
			int desiredDifference = Ramp.MaxDifference(requested, before);
			// Even a silent rejection must leave a durable recovery record when writing.
			if (desiredDifference != 0)
			{
				EnsureJournal(baseline);
				ushort[] actual = Native.WriteAndRead(identity, requested, baseline.AllowUnknown);
				int difference = Ramp.MaxDifference(actual, requested);
				Storage.Log("Display "+baseline.Target.Name+": gamma readback difference "+difference+" (allowed "+Ramp.ReadbackTolerance+"); observed change "+Ramp.MaxDifference(before,actual)+".",difference>Ramp.ReadbackTolerance?LogLevel.Error:LogLevel.Info);
				if (difference > Ramp.ReadbackTolerance)
					throw new InvalidOperationException("The graphics driver did not report the requested settings. The adjustment could not be verified (maximum difference " + difference + ").");
			}
			if (Ramp.MaxDifference(requested, baseline.Original) == 0 && baseline.OwnsJournal)
			{
				// Original was verified, so it is safe to remove the journal.
				File.Delete(Recovery.PathFor(identity)); baseline.OwnsJournal = false;
			}
		}

		internal Preview BeginPreview(string targetId)
		{
			Baseline baseline = Resolve(targetId);
			ushort[] previous = Native.Read(baseline.Target.Identity, baseline.AllowUnknown);
			Ramp.Validate(previous);
			return new Preview { Display = baseline, Previous = previous, PreviousName = baseline.ActiveName, PreviousId = baseline.ActiveId };
		}
		internal void PreviewValues(Preview preview, Adjustment adjustment)
		{
			try { Write(preview.Display, Ramp.Transform(preview.Display.Original, adjustment)); }
			catch (Exception error) { throw RecoverAfterFailure(preview.Display, error); }
		}
		internal void ConfirmPreview(Preview preview, Preset preset)
		{
			Baseline baseline = preview.Display;
			if (Ramp.MaxDifference(Native.Read(baseline.Target.Identity, baseline.AllowUnknown), Ramp.Transform(baseline.Original, preset.Values)) > Ramp.ReadbackTolerance)
				throw RecoverAfterFailure(baseline, new InvalidOperationException("The settings changed before confirmation. The preview is no longer active."));
			baseline.ActiveId = preset.Id; baseline.ActiveName = preset.Name;
		}
		internal void Revert(Preview preview)
		{
			try
			{
				Write(preview.Display, preview.Previous);
				preview.Display.ActiveName = preview.PreviousName; preview.Display.ActiveId = preview.PreviousId;
			}
			catch (Exception error) { throw RecoverAfterFailure(preview.Display, error); }
		}
		internal void Apply(Preset preset)
		{
			Baseline baseline = Resolve(preset.DisplayId);
			try
			{
				Write(baseline, Ramp.Transform(baseline.Original, preset.Values));
				baseline.ActiveId = preset.Id; baseline.ActiveName = preset.Name;
				Storage.Log("Applied preset \""+preset.Name+"\" to "+baseline.Target.Name+": "+preset.Values);
			}
			catch (Exception error) { throw RecoverAfterFailure(baseline, error); }
		}
		internal void RestoreOne(Baseline baseline, bool explicitRequest)
		{
			if (!baseline.OwnsJournal)
			{
				if (!explicitRequest || Ramp.MaxDifference(Native.Read(baseline.Target.Identity, baseline.AllowUnknown), baseline.Original) == 0)
				{
					baseline.ActiveId = "original"; baseline.ActiveName = "Original"; baseline.Blocked = false; return;
				}
				// Before an explicit reset writes a changed ramp, save Original too.
				Recovery.Create(baseline.Target.Identity, baseline.Original); baseline.OwnsJournal = true;
			}
			try
			{
				Recovery.Restore(baseline.Target.Identity, baseline.Original, baseline.AllowUnknown);
				File.Delete(Recovery.PathFor(baseline.Target.Identity)); baseline.OwnsJournal = false;
				baseline.Blocked = false; baseline.ActiveId = "original"; baseline.ActiveName = "Original";
			}
			catch { baseline.Blocked = true; throw; }
		}
		internal void RenameActive(string presetId, string name)
		{
			foreach (Baseline baseline in baselines.Values) if (baseline.ActiveId == presetId) baseline.ActiveName = name;
		}
		internal void RestorePreset(string presetId)
		{
			foreach (Baseline baseline in baselines.Values) if (baseline.ActiveId == presetId) RestoreOne(baseline, false);
		}
		internal void RestoreAll(bool explicitRequest)
		{
			List<string> errors = new List<string>();
			HashSet<string> connected = new HashSet<string>();
			if (explicitRequest) foreach (Native.Target target in Native.FindTargets()) connected.Add(target.Identity);
			foreach (Baseline baseline in baselines.Values)
			{
				if (!baseline.OwnsJournal && (!explicitRequest || !connected.Contains(baseline.Target.Identity))) continue;
				try { RestoreOne(baseline, explicitRequest); }
				catch (Exception error) { errors.Add(baseline.Target.Name + ": " + error.Message); Storage.Log("Restoration failed: "+baseline.Target.Name+"\r\nTechnical detail: "+error,LogLevel.Error); }
			}
			if (errors.Count != 0) throw new InvalidOperationException("Some display settings could not be restored. Pending recovery records were retained.\r\n" + string.Join("\r\n", errors.ToArray()));
		}
		private Exception RecoverAfterFailure(Baseline baseline, Exception error)
		{
			Storage.Log("Display adjustment failed.\r\nTechnical detail: "+error,LogLevel.Error);
			try
			{
				RestoreOne(baseline, false);
				return new InvalidOperationException("The adjustment failed. Original was restored, or no write was attempted. Technical detail: " + error.Message, error);
			}
			catch (Exception recoveryError)
			{
				baseline.Blocked = true;
				return new InvalidOperationException("The adjustment failed and Original could not be verified. No further adjustments to this display; reconnect it in SDR and recover. Technical detail: " + error.Message + " / " + recoveryError.Message, error);
			}
		}
	}
}

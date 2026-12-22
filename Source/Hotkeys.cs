// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DisplayPresetManager
{
	internal sealed class HotkeyManager
	{
		internal sealed class Binding
		{
			public string Id, Name;
			public KeyAssignment Assignment;
		}
		private readonly Form window;
		private readonly Dictionary<int, Binding> registrations = new Dictionary<int, Binding>();
		private int nextId = 100;
		internal bool Faulted { get; private set; }
		internal HotkeyManager(Form window) { this.window = window; }

		internal static List<Binding> Bindings(Configuration configuration)
		{
			List<Binding> result = new List<Binding>();
			result.Add(new Binding { Id = "original", Name = "Original", Assignment = configuration.OriginalHotkey });
			result.Add(new Binding { Id = "toggle", Name = "Toggle preset hotkeys", Assignment = configuration.ToggleHotkey });
			foreach (Preset preset in configuration.Presets) result.Add(new Binding { Id = preset.Id, Name = preset.Name, Assignment = preset.Hotkey });
			return result;
		}
		// Check two staged hotkey edits together. Their original bindings are
		// excluded, so swapping the preset and toggle assignments is valid.
		internal static string ConflictForEdit(string presetId, KeyAssignment assignment, KeyAssignment other, string otherName, List<Binding> existing)
		{
			if (!assignment.Assigned) return null;
			if (other.Assigned && assignment.Signature == other.Signature)
				return "Already assigned to " + otherName + ". Choose a different combination.";
			foreach (Binding binding in existing)
				if (binding.Id != presetId && binding.Id != "toggle" && binding.Assignment.Assigned && binding.Assignment.Signature == assignment.Signature)
					return "Already assigned to " + binding.Name + ". Choose a different combination.";
			return null;
		}
		internal static string Fingerprint(Configuration configuration)
		{
			List<string> items = new List<string>();
			foreach (Binding binding in Bindings(configuration))
				if (binding.Assignment.Assigned) items.Add(binding.Id + "=" + binding.Assignment.Signature);
			items.Sort(StringComparer.Ordinal); return string.Join(";", items.ToArray()) + "|" + configuration.HotkeysEnabled;
		}
		internal string ReleaseAll()
		{
			List<string> errors = new List<string>();
			foreach (int id in new List<int>(registrations.Keys))
			{
				if (!Native.UnregisterHotKey(window.Handle, id))
				{
					Faulted = true; errors.Add(registrations[id].Name + " (Windows error " + Marshal.GetLastWin32Error() + ")");
				}
				else registrations.Remove(id);
			}
			return string.Join(", ", errors.ToArray());
		}

		internal List<string> Register(Configuration configuration, bool verifyDisabled)
		{
			List<string> errors = new List<string>();
			if (Faulted) { errors.Add("Restart Display Preset Manager because a hotkey could not be released."); return errors; }
			foreach (Binding binding in Bindings(configuration))
			{
				if (!binding.Assignment.Assigned) continue;
				bool enabled = configuration.HotkeysEnabled || binding.Id == "toggle";
				if (!enabled && !verifyDisabled) continue;
				if (nextId >= 0xBFFF) { errors.Add("Hotkey identifier limit reached. Restart the application."); break; }
				int id = nextId++;
				if (!Native.RegisterHotKey(window.Handle, id, binding.Assignment.Modifiers | 0x4000, (uint)binding.Assignment.Key))
				{
					errors.Add(binding.Name + " (" + binding.Assignment + "): already in use or unavailable; Windows error " + Marshal.GetLastWin32Error());
					continue;
				}
				registrations.Add(id, binding);
				if (!enabled)
				{
					if (!Native.UnregisterHotKey(window.Handle, id)) { Faulted = true; errors.Add("Could not release the validation hotkey for " + binding.Name); break; }
					registrations.Remove(id);
				}
			}
			return errors;
		}

		internal Binding Lookup(int id)
		{
			Binding binding;
			return !Faulted && registrations.TryGetValue(id, out binding) ? binding : null;
		}
	}
}

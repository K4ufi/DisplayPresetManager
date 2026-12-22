// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace DisplayPresetManager
{
	public sealed class KeyAssignment
	{
		public uint Modifiers { get; set; }
		public int Key { get; set; }
		// Read-only label for people inspecting a settings/export file. The
		// numeric Windows key and modifier mask remain the source of truth.
		public string Shortcut { get { return ToString(); } }
		internal bool Assigned { get { return Key != 0; } }
		public override string ToString()
		{
			if (!Assigned) return "Not assigned";
			return ((Modifiers & 2) != 0 ? "Ctrl + " : "") + ((Modifiers & 1) != 0 ? "Alt + " : "") + ((Modifiers & 4) != 0 ? "Shift + " : "") + ((Modifiers & 8) != 0 ? "Win + " : "") + HotkeyRules.KeyName((Keys)Key);
		}
		internal string Signature { get { return Modifiers + ":" + Key; } }
	}

	public sealed class Preset
	{
		public string Id { get; set; }
		public string Name { get; set; }
		// Old or manually named presets keep their names; only new default
		// names explicitly accepted by the user follow the saved values.
		public bool AutoName { get; set; }
		public string DisplayId { get; set; }
		public string DisplayLabel { get; set; }
		// Imported classic schemes retain their exact 8-bit brightness step.
		// BrightnessValue is the percentage shown to people; Brightness is the
		// numeric source of truth (legacy steps or standard percentage points).
		public bool RivaTunerCurve { get; set; }
		public int Brightness { get; set; }
		public string BrightnessValue { get { return Adjustment.BrightnessText(Brightness,RivaTunerCurve,CultureInfo.InvariantCulture); } }
		public int Contrast { get; set; }
		public int GammaPercent { get; set; }
		public KeyAssignment Hotkey { get; set; }
		internal Adjustment Values { get { return new Adjustment(Brightness, Contrast, GammaPercent,RivaTunerCurve); } }
		internal static string SuggestedName(Adjustment values,CultureInfo culture)
		{
			return string.Format(culture,"BRI: {0}, CON: {1:+0;-0;0}%, GAM: {2:F2}",
				values.BrightnessText(culture),values.Contrast,values.GammaPercent/100.0);
		}
	}

	public sealed class Configuration
	{
		public int Version { get; set; }
		public string Theme { get; set; }
		public bool HotkeysEnabled { get; set; }
		public bool CloseToTray { get; set; }
		public KeyAssignment OriginalHotkey { get; set; }
		public KeyAssignment ToggleHotkey { get; set; }
		public List<Preset> Presets { get; set; }
		internal static Configuration Defaults()
		{
			return new Configuration { Version = 1, Theme = "System", HotkeysEnabled = true, CloseToTray = true,
				OriginalHotkey = new KeyAssignment(), ToggleHotkey = new KeyAssignment(), Presets = new List<Preset>() };
		}
	}

	internal static class HotkeyRules
	{
		// Keep virtual-key numbers stable in storage and registration. Only these
		// presentation labels change; enum aliases such as Next are not keycaps.
		[DllImport("user32.dll")]
		private static extern IntPtr GetKeyboardLayout(uint threadId);
		[DllImport("user32.dll", EntryPoint="MapVirtualKeyExW")]
		private static extern uint MapVirtualKeyForLayout(uint code, uint mapType, IntPtr layout);

		internal static string KeyName(Keys key)
		{
			int code=(int)key;
			if(code >= (int)Keys.F1 && code <= (int)Keys.F24)
				return "F"+(code-(int)Keys.F1+1).ToString(CultureInfo.InvariantCulture);
			if(code >= (int)Keys.A && code <= (int)Keys.Z)
				return ((char)code).ToString();
			if(code >= (int)Keys.D0 && code <= (int)Keys.D9)
				return (code-(int)Keys.D0).ToString(CultureInfo.InvariantCulture);
			if(code >= (int)Keys.NumPad0 && code <= (int)Keys.NumPad9)
				return "Numpad "+(code-(int)Keys.NumPad0).ToString(CultureInfo.InvariantCulture);
			switch(key)
			{
				case Keys.None: return "None";
				case Keys.Tab: return "Tab";
				case Keys.Escape: return "Esc";
				case Keys.Enter: return "Enter";
				case Keys.Back: return "Backspace";
				case Keys.Home: return "Home";
				case Keys.End: return "End";
				case Keys.Insert: return "Insert";
				case Keys.Delete: return "Delete";
				case Keys.PageUp: return "Page Up";
				case Keys.PageDown: return "Page Down";
				case Keys.Up: return "Up arrow";
				case Keys.Down: return "Down arrow";
				case Keys.Left: return "Left arrow";
				case Keys.Right: return "Right arrow";
				case Keys.Space: return "Space";
				case Keys.PrintScreen: return "Print Screen";
				case Keys.Add: return "Numpad +";
				case Keys.Subtract: return "Numpad -";
				case Keys.Multiply: return "Numpad *";
				case Keys.Divide: return "Numpad /";
				case Keys.Decimal: return "Numpad decimal";
				case Keys.Oem1: return LayoutKeyName(key,"OEM key 1");
				case Keys.Oem2: return LayoutKeyName(key,"OEM key 2");
				case Keys.Oem3: return LayoutKeyName(key,"OEM key 3");
				case Keys.Oem4: return LayoutKeyName(key,"OEM key 4");
				case Keys.Oem5: return LayoutKeyName(key,"OEM key 5");
				case Keys.Oem6: return LayoutKeyName(key,"OEM key 6");
				case Keys.Oem7: return LayoutKeyName(key,"OEM key 7");
				case Keys.Oem8: return LayoutKeyName(key,"OEM key 8");
				case Keys.Oem102: return LayoutKeyName(key,"OEM key 102");
				case Keys.Oemplus: return LayoutKeyName(key,"OEM plus");
				case Keys.OemMinus: return LayoutKeyName(key,"OEM minus");
				case Keys.Oemcomma: return LayoutKeyName(key,"OEM comma");
				case Keys.OemPeriod: return LayoutKeyName(key,"OEM period");
				default: return "Key "+code.ToString(CultureInfo.InvariantCulture);
			}
		}

		private static string LayoutKeyName(Keys key,string fallback)
		{
			try
			{
				// MAPVK_VK_TO_CHAR uses the unshifted character of the current
				// keyboard layout, including national letters and dead keys.
				uint mapped=MapVirtualKeyForLayout((uint)key,2,GetKeyboardLayout(0));
				char character=(char)(mapped & 0xFFFF);
				if(character != '\0' && !char.IsControl(character) && !char.IsWhiteSpace(character) && !char.IsSurrogate(character))
					return character.ToString();
			}
			catch (DllNotFoundException) { }
			catch (EntryPointNotFoundException) { }
			return fallback;
		}

		internal static List<Keys> KeysList()
		{
			List<Keys> list = new List<Keys> { Keys.None };
			for (int key = (int)Keys.F1; key <= (int)Keys.F24; key++) list.Add((Keys)key);
			list.AddRange(new[] { Keys.Tab, Keys.Escape, Keys.Enter, Keys.Back, Keys.Home, Keys.End, Keys.Insert, Keys.Delete, Keys.PageUp, Keys.PageDown, Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.Space, Keys.PrintScreen, Keys.Add, Keys.Subtract, Keys.Multiply, Keys.Divide, Keys.Decimal, Keys.Oem1, Keys.Oem2, Keys.Oem3, Keys.Oem4, Keys.Oem5, Keys.Oem6, Keys.Oem7, Keys.Oem8, Keys.Oem102, Keys.Oemplus, Keys.OemMinus, Keys.Oemcomma, Keys.OemPeriod });
			for (int key = (int)Keys.A; key <= (int)Keys.Z; key++) list.Add((Keys)key);
			for (int key = (int)Keys.D0; key <= (int)Keys.D9; key++) list.Add((Keys)key);
			for (int key = (int)Keys.NumPad0; key <= (int)Keys.NumPad9; key++) list.Add((Keys)key);
			return list;
		}
		internal static string Block(KeyAssignment assignment)
		{
			if (assignment == null) return "Missing hotkey.";
			uint modifiers = assignment.Modifiers;
			Keys key = (Keys)assignment.Key;
			if ((modifiers & ~15u) != 0 || !KeysList().Contains(key)) return "Unsupported key or modifier.";
			if (key == Keys.None) return modifiers == 0 ? null : "Choose a non-modifier key or None.";
			if ((modifiers & 8) != 0) return "Windows-key combinations are reserved for the operating system.";
			if (key == Keys.F12) return "F12 is reserved for debugging, including modifier combinations.";
			if ((modifiers & 1) != 0 && (key == Keys.F4 || key == Keys.Tab || key == Keys.Escape || key == Keys.Space)) return "This Alt combination is reserved for essential window navigation or closing.";
			if ((modifiers & 2) != 0 && (key == Keys.Tab || key == Keys.Escape)) return "This Ctrl combination is reserved for tab, Start or Task Manager navigation.";
			if ((modifiers & 3) == 3 && key == Keys.Delete) return "Ctrl+Alt+Delete is a Windows security shortcut.";
			return null;
		}
		internal static string Warning(KeyAssignment assignment)
		{
			if (assignment == null || !assignment.Assigned || Block(assignment) != null) return null;
			Keys key = (Keys)assignment.Key; uint modifiers = assignment.Modifiers;
			if (modifiers == 0) return "A single-key global shortcut may interfere with typing, navigation or game controls.";
			if ((modifiers & 3) == 3 && (((int)key >= (int)Keys.A && (int)key <= (int)Keys.Z) || ((int)key >= (int)Keys.D0 && (int)key <= (int)Keys.D9) || ((int)key >= (int)Keys.Oem1 && (int)key <= (int)Keys.Oem102)))
				return "Ctrl+Alt can act as AltGr on international keyboards and interfere with special characters.";
			if (modifiers == 2 && ((int)key >= (int)Keys.A && (int)key <= (int)Keys.Z || key == Keys.Home || key == Keys.End || key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || key == Keys.Back || key == Keys.Delete || key == Keys.Insert))
				return "This Ctrl combination may replace a common editing, browser or navigation shortcut.";
			if (modifiers == 6 && ((int)key >= (int)Keys.A && (int)key <= (int)Keys.Z || key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down))
				return "This combination may replace a common application shortcut.";
			if (modifiers == 4 && (key == Keys.Delete || key == Keys.Insert || key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || key == Keys.Home || key == Keys.End))
				return "This combination is commonly used for editing or selection.";
			if (modifiers == 1 && (key == Keys.Left || key == Keys.Right || key == Keys.Enter || key == Keys.PrintScreen))
				return "This combination is commonly used for navigation, window mode or screenshots.";
			if (key == Keys.PrintScreen) return "This key is commonly used for screenshots.";
			return null;
		}
	}

	internal enum LogLevel { Info, Warning, Error }

	internal static class Storage
	{
		internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayPresetManager");
		internal static readonly string ConfigPath = Path.Combine(Folder, "settings.json");
		internal static readonly string BackupPath = Path.Combine(Folder, "settings.backup.json");
		internal static readonly string RecoveryFolder = Path.Combine(Folder, "Recovery");
		internal static readonly string LogFolder = Path.Combine(Folder, "Logs");
		internal static readonly string LogPath = Path.Combine(LogFolder, "DisplayPresetManager.log");
		internal static readonly string PreviousLogPath = Path.Combine(LogFolder, "DisplayPresetManager-previous.log");
		private static readonly string LegacyLogPath = Path.Combine(Folder, "DisplayPresetManager.log");
		private static readonly object LogLock = new object();
		private static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 32 }; }

		internal static string FormatLogEntry(DateTimeOffset timestamp,LogLevel level,string message)
		{
			string prefix=timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff zzz",CultureInfo.InvariantCulture)+
				" | "+level.ToString().ToUpperInvariant().PadRight(7)+" | ";
			string details=(message??"").Replace("\r\n","\n").Replace('\r','\n');
			return prefix+details.Replace("\n",Environment.NewLine+new string(' ',prefix.Length))+Environment.NewLine;
		}

		internal static void Log(string message,LogLevel level=LogLevel.Info)
		{
			try
			{
				lock(LogLock)
				{
					Directory.CreateDirectory(LogFolder);
					if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 1024 * 1024)
					{
						if (File.Exists(PreviousLogPath)) File.Delete(PreviousLogPath);
						File.Move(LogPath, PreviousLogPath);
					}
					File.AppendAllText(LogPath,FormatLogEntry(DateTimeOffset.Now,level,message),new UTF8Encoding(false));
				}
			}
			catch (Exception) { } // Logging must not interfere with display recovery.
		}

		// Both export actions must avoid overwriting application settings, logs,
		// legacy logs or any safety-critical recovery record.
		internal static bool IsProtectedExportPath(string path)
		{
			string fullPath=Path.GetFullPath(path);
			foreach(string reserved in new[]{ConfigPath,BackupPath,LegacyLogPath,LegacyLogPath+".old",LogFolder,RecoveryFolder})
				if(fullPath.Equals(reserved,StringComparison.OrdinalIgnoreCase))return true;
			foreach(string directory in new[]{LogFolder,RecoveryFolder})
				if(fullPath.StartsWith(directory+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return true;
			return false;
		}

		internal static bool ValidId(string id) { return !string.IsNullOrEmpty(id) && Regex.IsMatch(id, @"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant); }
		internal static bool ValidName(string name) { return !string.IsNullOrWhiteSpace(name) && name == name.Trim() && name.Length <= 64 && name.IndexOfAny(new[] {'\r','\n','\t','\0'}) < 0 && !name.Equals("Original", StringComparison.OrdinalIgnoreCase); }
		internal static void Validate(Configuration config)
		{
			if (config == null || (config.Version < 1 || config.Version > 3) || config.Presets == null || config.Presets.Count > 100)
				throw new InvalidDataException("Unsupported or damaged settings format (maximum 100 presets).");
			if (config.Theme != "System" && config.Theme != "Dark" && config.Theme != "Light") throw new InvalidDataException("Unknown appearance setting.");
			HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			HashSet<string> keys = new HashSet<string>();
			ValidateKey(config.OriginalHotkey, keys); ValidateKey(config.ToggleHotkey, keys);
			foreach (Preset preset in config.Presets)
			{
				Guid parsed;
				if (preset == null || !Guid.TryParseExact(preset.Id, "N", out parsed) || !ids.Add(preset.Id) || !ValidName(preset.Name) || !names.Add(preset.Name))
					throw new InvalidDataException("A preset has a missing, invalid or duplicate name/ID.");
				if (preset.DisplayId != "primary" && !ValidId(preset.DisplayId)) throw new InvalidDataException("A preset has an invalid monitor target.");
				if (preset.DisplayLabel == null || preset.DisplayLabel.Length > 256 || preset.DisplayLabel.IndexOfAny(new[] {'\r','\n','\0'}) >= 0) throw new InvalidDataException("A preset has an invalid display label.");
				if(preset.RivaTunerCurve && config.Version<2) throw new InvalidDataException("Imported RivaTuner presets require configuration format 2.");
				Adjustment values = preset.Values; // Constructor enforces supported slider ranges.
				if(values.RequiresExtendedFormat && config.Version<3)throw new InvalidDataException("Extended native preset values require configuration format 3.");
				ValidateKey(preset.Hotkey, keys);
			}
		}

		private static void ValidateKey(KeyAssignment key, HashSet<string> keys)
		{
			string reason = HotkeyRules.Block(key);
			if (reason != null) throw new InvalidDataException(reason);
			if (key.Assigned && !keys.Add(key.Signature)) throw new InvalidDataException("Duplicate hotkey: " + key);
		}
		// The framework serializer already produces valid escaped JSON. Only
		// insert whitespace outside string literals; preserve their bytes exactly.
		internal static string FormatJson(string json)
		{
			StringBuilder output=new StringBuilder(json.Length+256);
			int indent=0;
			bool inString=false,escaped=false;
			for(int index=0;index<json.Length;index++)
			{
				char character=json[index];
				if(inString)
				{
					output.Append(character);
					if(escaped)escaped=false;
					else if(character=='\\')escaped=true;
					else if(character=='"')inString=false;
					continue;
				}
				if(character=='"'){inString=true;output.Append(character);}
				else if(character=='{'||character=='[')
				{
					output.Append(character);
					char closing=character=='{'?'}':']';
					int nextIndex=index+1;
					while(nextIndex<json.Length&&char.IsWhiteSpace(json[nextIndex]))nextIndex++;
					if(nextIndex<json.Length&&json[nextIndex]==closing){output.Append(closing);index=nextIndex;}
					else {indent++;AppendJsonLine(output,indent);}
				}
				else if(character=='}'||character==']')
				{
					indent--;AppendJsonLine(output,indent);output.Append(character);
				}
				else if(character==','){output.Append(character);AppendJsonLine(output,indent);}
				else if(character==':')output.Append(": ");
				else if(!char.IsWhiteSpace(character))output.Append(character);
			}
			return output.AppendLine().ToString();
		}
		private static void AppendJsonLine(StringBuilder output,int indent)
		{
			output.AppendLine();output.Append('\t',indent);
		}
		internal static string Serialize(Configuration config) { Validate(config); return FormatJson(Serializer().Serialize(config)); }
		internal static Configuration Parse(string json) { Configuration config = Serializer().Deserialize<Configuration>(json); Validate(config); return config; }
		internal static Configuration Clone(Configuration config) { return Parse(Serialize(config)); }
		internal static Configuration Read(string path)
		{
			if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("Settings file is larger than 1 MB.");
			return Parse(File.ReadAllText(path, Encoding.UTF8));
		}
		internal static void Save(Configuration config)
		{
			Directory.CreateDirectory(Folder);
			string json = Serialize(config);
			string temporary = Path.Combine(Folder, "settings-" + Guid.NewGuid().ToString("N") + ".tmp");
			try
			{
				byte[] bytes = new UTF8Encoding(false).GetBytes(json);
				using (FileStream stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
				{
					stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
				}
				Read(temporary);
				if (File.Exists(ConfigPath))
				{
					// Only replace a valid current file; retain the last known good file.
					Read(ConfigPath);
					File.Replace(temporary, ConfigPath, BackupPath, true);
				}
				else File.Move(temporary, ConfigPath);
				Log("Saved settings ("+config.Presets.Count+" custom preset(s)).");
			}
			finally { if (File.Exists(temporary)) File.Delete(temporary); }
		}

		internal static Configuration LoadInteractive()
		{
			if (!File.Exists(ConfigPath))
			{
				if (!File.Exists(BackupPath)) return Configuration.Defaults();
				if (MessageDialog.Show("The main configuration is missing. Load its last known good backup?", "Configuration recovery", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1) != DialogResult.Yes)
					throw new InvalidOperationException("Configuration recovery cancelled. Existing backup retained.");
				Configuration backup = Read(BackupPath); Save(backup); return backup;
			}
			try { return Read(ConfigPath); }
			catch (Exception error)
			{
				Log("Configuration read failed: " + error.Message,LogLevel.Error);
				Configuration recovered = null;
				try { if (File.Exists(BackupPath)) recovered = Read(BackupPath); } catch (Exception failure) { Log("Backup invalid: " + failure.Message,LogLevel.Warning); }
				string question = recovered == null ? "Settings and backup could not be read. Preserve the damaged settings file and start with defaults?" : "Settings could not be read. Preserve the damaged settings file and use the last valid backup?";
				if (MessageDialog.Show(question + "\r\n\r\nTechnical detail: " + error.Message, "Configuration recovery", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
					throw new InvalidOperationException("Configuration recovery cancelled. No files replaced.");
				File.Move(ConfigPath, ConfigPath + ".damaged-" + Guid.NewGuid().ToString("N"));
				Configuration config = recovered ?? Configuration.Defaults(); Save(config); return config;
			}
		}
	}

	// Adapter from previously tested recovery mechanism; a separate journal per
	// physical interface, not a GDI DISPLAY number.
	internal static class Recovery
	{
		internal static void Log(string message,LogLevel level=LogLevel.Info) { Storage.Log(message,level); }
		internal static string PathFor(string identity)
		{
			if (!Storage.ValidId(identity)) throw new InvalidDataException("Invalid monitor recovery identity.");
			return Path.Combine(Storage.RecoveryFolder, identity + ".txt");
		}
		internal static void Create(string identity, ushort[] original)
		{
			Directory.CreateDirectory(Storage.RecoveryFolder);
			Ramp.Validate(original);
			byte[] bytes = new UTF8Encoding(false).GetBytes("DPM-1\r\n" + identity + "\r\n" + Ramp.Encode(original) + "\r\n");
			using (FileStream stream = new FileStream(PathFor(identity), FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
			}
		}
		internal static ushort[] Load(string identity)
		{
			string path = PathFor(identity);
			if (new FileInfo(path).Length > 4096) throw new InvalidDataException("Unexpected recovery file size.");
			string[] lines = File.ReadAllLines(path);
			if (lines.Length != 3 || lines[0] != "DPM-1" || lines[1] != identity) throw new InvalidDataException("Recovery record identity did not match.");
			return Ramp.Decode(lines[2]);
		}
		internal static void Restore(string identity, ushort[] original, bool allowUnknown)
		{
			ushort[] before = Native.Read(identity, allowUnknown);
			ushort[] actual = Ramp.MaxDifference(before, original) == 0 ? before : Native.WriteAndRead(identity, original, allowUnknown);
			int difference = Ramp.MaxDifference(actual, original);
			Log("Restore original: maximum readback difference " + difference + " (allowed " + Ramp.ReadbackTolerance + ").",difference>Ramp.ReadbackTolerance?LogLevel.Error:LogLevel.Info);
			if (difference > Ramp.ReadbackTolerance) throw new InvalidOperationException("The original gamma ramp could not be verified (maximum readback difference " + difference + ").");
		}
		internal static bool RecoverPending(bool allowUnknown,out bool recovered)
		{
			recovered=false;
			string poc = Path.Combine(Storage.Folder, "ProofOfConcept", "original-ramp.txt");
			if (File.Exists(poc)) throw new InvalidOperationException("A prior proof-of-concept recovery file still exists. Use the proof-of-concept application to restore it before using v1.0.");
			if (!Directory.Exists(Storage.RecoveryFolder)) return true;
			string[] records = Directory.GetFiles(Storage.RecoveryFolder, "*.txt");
			if (records.Length == 0) return true;
			if (MessageDialog.Show("A previous session left " + records.Length + " unconfirmed original display recovery record(s). Restore them before starting?\r\n\r\nOnly an exact connected monitor identity in SDR will be restored. Choose No to leave all records untouched and exit.", "Recover original display settings", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
			{
				Log("Startup cancelled: user declined recovery.");
				return false;
			}
			List<string> failures = new List<string>();
			foreach (string record in records)
			{
				try
				{
					string identity = Path.GetFileNameWithoutExtension(record);
					ushort[] original = Load(identity);
					Restore(identity, original, allowUnknown);
					File.Delete(record);
				}
				catch (Exception error) { failures.Add(error.Message); Log("Recovery failed.\r\nTechnical detail: " + error,LogLevel.Error); }
			}
			if (failures.Count > 0)
			{
				MessageDialog.Show("Some settings could not be restored. Reconnect the original display(s) in SDR and retry. Unresolved recovery records were retained.\r\n\r\n" + string.Join("\r\n", failures.ToArray()), "Recovery incomplete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return false;
			}
			// Never capture a new baseline while any pending record remains.
			// Each successful Restore above includes readback verification before
			// deletion; each failure stops startup.
			if (Directory.GetFiles(Storage.RecoveryFolder,"*.txt").Length != 0)
			{
				Log("Startup cancelled: additional recovery records remain.",LogLevel.Warning);
				MessageDialog.Show("Additional recovery records remain. No new display session was started. Restart the application to recover them.", "Recovery incomplete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return false;
			}
			recovered=true;
			Log("Recovery complete. All "+records.Length+" original display record(s) restored and verified. Continuing startup to capture a fresh baseline.");
			return true;
		}
	}
}

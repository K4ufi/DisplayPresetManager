// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Display Preset Manager")]
[assembly: AssemblyDescription("Display brightness, contrast and gamma presets with global hotkeys")]
[assembly: AssemblyProduct("Display Preset Manager")]
[assembly: AssemblyCopyright("Copyright (C) 2026 Display Preset Manager contributors")]
[assembly: AssemblyVersion("1.0.20.0")]
[assembly: AssemblyFileVersion("1.0.20.0")]
[assembly: AssemblyInformationalVersion("1.0.20-beta")]
// All unmanaged imports in this assembly are Windows system APIs.
// Do not probe the application directory, working directory or PATH for them.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace DisplayPresetManager
{
	internal sealed class StartupRegistration
	{
		private const string KeyName = @"Software\Microsoft\Windows\CurrentVersion\Run";
		private const string ValueName = "DisplayPresetManager";
		private readonly string command;
		internal StartupRegistration()
		{
			command = Quote(Application.ExecutablePath) + " --tray";
		}
		private static string Quote(string path) { if (path.IndexOf('"')>=0) throw new InvalidOperationException("Startup path contains an invalid quote."); return "\"" + path + "\""; }
		internal bool IsConfigured()
		{
			using(RegistryKey key=Registry.CurrentUser.OpenSubKey(KeyName)) return key!=null&&key.GetValue(ValueName)!=null;
		}
		internal void Set(bool enabled)
		{
			using(RegistryKey key=Registry.CurrentUser.CreateSubKey(KeyName))
			{
				if(key==null)throw new IOException("Could not open the current-user startup key.");
				if(enabled)key.SetValue(ValueName,command,RegistryValueKind.String);else key.DeleteValue(ValueName,false);
			}
		}
	}

	public static class Program
	{
		[STAThread]
		public static void Main(string[] arguments)
		{
			if(Array.IndexOf(arguments,"--self-test")>=0)
			{
				Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
				Theme.LoadSavedPreference();
				try{MessageDialog.Show(SelfTest(),"Display Preset Manager self-test");}
				catch(Exception error){Environment.ExitCode=1;MessageDialog.Show(error.ToString(),"Self-test failed",MessageBoxButtons.OK,MessageBoxIcon.Error);}
				return;
			}
			Run(Array.IndexOf(arguments,"--tray")>=0);
		}

		public static string SelfTest()
		{
			// Inspect the assembly's own metadata without loading an unmanaged
			// library or modifying Windows. Keep per-method overrides prohibited.
			Assembly assembly=typeof(Program).Assembly;
			object[] searchPaths=assembly.GetCustomAttributes(typeof(DefaultDllImportSearchPathsAttribute),false);
			if(searchPaths.Length!=1 || ((DefaultDllImportSearchPathsAttribute)searchPaths[0]).Paths!=DllImportSearchPath.System32)
				throw new Exception("Native DLL search path must be restricted to the Windows system directory.");
			int nativeImports=0;
			foreach(Type type in assembly.GetTypes())
				foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly))
				{
					if((method.Attributes&MethodAttributes.PinvokeImpl)==0)continue;
					nativeImports++;
					DllImportAttribute import=(DllImportAttribute)Attribute.GetCustomAttribute(method,typeof(DllImportAttribute));
					if(import==null || (import.Value!="user32.dll" && import.Value!="gdi32.dll" && import.Value!="dwmapi.dll") ||
						method.IsDefined(typeof(DefaultDllImportSearchPathsAttribute),false))
						throw new Exception("Unexpected native DLL import or search-path override: "+type.FullName+"."+method.Name);
				}
			if(nativeImports==0)throw new Exception("Native DLL metadata was not found.");
			Size minimumLayout=new Size(980,692);
			if(Theme.ContentSize(new Size(1200,900),minimumLayout,17,17)!=new Size(1200,900) ||
				Theme.ContentSize(new Size(900,600),minimumLayout,17,17)!=minimumLayout ||
				Theme.ContentSize(new Size(980,680),minimumLayout,17,17)!=minimumLayout ||
				Theme.ContentSize(new Size(970,700),minimumLayout,17,17)!=minimumLayout ||
				Theme.ContentSize(new Size(1200,660),minimumLayout,17,17)!=new Size(1183,692))
				throw new Exception("Scrollable viewport layout sizing failed.");
			ushort[] identity=new ushort[768];for(int index=0;index<identity.Length;index++)identity[index]=(ushort)((index%256)*257);
			if(Ramp.MaxDifference(identity,Ramp.Transform(identity,new Adjustment(0,0,100)))!=0)throw new Exception("Neutral transform failed.");
			if(Ramp.MaxDifference(identity,Ramp.Decode(Ramp.Encode(identity)))!=0)throw new Exception("Recovery encoding failed.");
			if(Ramp.Transform(identity,new Adjustment(5,0,100))[128]<=identity[128]||Ramp.Transform(identity,new Adjustment(-5,0,100))[128]>=identity[128]||Ramp.Transform(identity,new Adjustment(0,0,125))[128]<=identity[128]||Ramp.Transform(identity,new Adjustment(0,10,100))[64]>=identity[64])throw new Exception("Adjustment direction failed.");
			foreach(int brightness in new[]{-20,0,20})foreach(int contrast in new[]{-20,0,20})foreach(int gamma in new[]{75,100,150})Ramp.Validate(Ramp.Transform(identity,new Adjustment(brightness,contrast,gamma)));
			// All presets share the same slider axes. Both exact brightness
			// encodings must round-trip without changing stored values.
			foreach(bool legacy in new[]{false,true})
			{
				int limit=legacy?Adjustment.LegacyBrightnessLimit:Adjustment.StandardBrightnessLimit;
				int previousPosition=-SliderScale.BrightnessLimit-1;
				for(int brightness=-limit;brightness<=limit;brightness++)
				{
					int position=SliderScale.BrightnessPosition(brightness,legacy);
					if(position<=previousPosition || Math.Abs(position)>SliderScale.BrightnessLimit ||
						SliderScale.BrightnessValue(position,legacy)!=brightness)
						throw new Exception("Shared brightness slider conversion failed.");
					previousPosition=position;
				}
				if(SliderScale.BrightnessValue(-SliderScale.BrightnessLimit,legacy)!=-limit ||
					SliderScale.BrightnessValue(SliderScale.BrightnessLimit,legacy)!=limit)
					throw new Exception("Shared brightness slider endpoints failed.");
			}
			if(SliderScale.BrightnessPosition(20,false)!=SliderScale.BrightnessPosition(51,true) ||
				SliderScale.BrightnessPosition(0,false)!=SliderScale.BrightnessPosition(0,true))
				throw new Exception("Equal brightness values have unequal positions.");
			foreach(int gammaValue in new[]{50,100,150,220,300,400,600})
			{
				Adjustment nativeGamma=new Adjustment(0,0,gammaValue), importedGamma=new Adjustment(0,0,gammaValue,true);
				if(Ramp.MaxDifference(Ramp.Transform(identity,nativeGamma),Ramp.Transform(identity,importedGamma))>1)
					throw new Exception("Native/imported gamma-only curves differ.");
			}
			Configuration extendedConfig=Configuration.Defaults();
			extendedConfig.Presets.Add(new Preset{Id="c0c0c0c0c0c0c0c0c0c0c0c0c0c0c0c0",Name="Extended",DisplayId="primary",DisplayLabel="Primary display",Brightness=0,Contrast=30,GammaPercent=400,Hotkey=new KeyAssignment()});
			bool requiresNewFormat=false;
			try { Storage.Validate(extendedConfig); } catch(InvalidDataException) { requiresNewFormat=true; }
			if(!requiresNewFormat)throw new Exception("Extended values accepted in an older format.");
			extendedConfig.Version=3;
			Configuration extendedRoundTrip=Storage.Clone(extendedConfig);
			if(extendedRoundTrip.Version!=3 || extendedRoundTrip.Presets[0].Contrast!=30 ||
				extendedRoundTrip.Presets[0].GammaPercent!=400 || extendedRoundTrip.Presets[0].RivaTunerCurve)
				throw new Exception("Extended native preset round-trip failed.");
			bool rejectedRange=false;
			try { Ramp.Transform(identity,new Adjustment(0,-82,100)); } catch(InvalidDataException) { rejectedRange=true; }
			if(!rejectedRange)throw new Exception("Insufficient tonal range accepted.");
			// RivaTuner 2.24 calibration samples: exact signed little-endian fields
			// and the observed classic/all-channel trailer. No registry access.
			byte[] classicTail={3,0,0,0,0,2,2,2,0,0,255,255,0,0,255,255,0,0,255,255};
			int[,] samples={{0,0,50,100},{0,10,55,150},{0,14,62,220},{0,21,70,300},{0,30,80,400},{11,0,50,100},{-11,-10,50,100},{0,0,30,80}};
			List<LegacyRivaTuner.Scheme> legacySchemes=new List<LegacyRivaTuner.Scheme>();
			for(int sample=0;sample<samples.GetLength(0);sample++)
			{
				byte[] record=new byte[56];
				for(int group=0;group<3;group++)
					for(int channel=0;channel<3;channel++)
					{
						int number=samples[sample,group],offset=(group*3+channel)*4;
						for(int shift=0;shift<4;shift++)record[offset+shift]=unchecked((byte)(number>>(shift*8)));
					}
				Buffer.BlockCopy(classicTail,0,record,36,classicTail.Length);
				string reason;
				Adjustment decoded=LegacyRivaTuner.Decode(record,out reason);
				if(decoded==null || reason!=null || decoded.Brightness!=samples[sample,0] || decoded.Contrast!=samples[sample,1] ||
					decoded.GammaPercent!=samples[sample,3] || !decoded.RivaTunerCurve)
					throw new Exception("RivaTuner calibration decode failed: "+sample);
				Ramp.Validate(Ramp.Transform(identity,decoded));
				LegacyRivaTuner.AddScheme(legacySchemes,"Test"+sample,"DISPLAY1",record);
				LegacyRivaTuner.AddScheme(legacySchemes,"tEST"+sample,"DISPLAY6",(byte[])record.Clone());
				byte[] changed=(byte[])record.Clone();changed[4]^=1;
				if(LegacyRivaTuner.Decode(changed,out reason)!=null)throw new Exception("Unequal RGB channels accepted.");
				changed=(byte[])record.Clone();changed[36]^=1;
				if(LegacyRivaTuner.Decode(changed,out reason)!=null)throw new Exception("Unknown binary trailer accepted.");
			}
			if(legacySchemes.Count!=8 || legacySchemes.Exists(delegate(LegacyRivaTuner.Scheme scheme){return scheme.Displays.Count!=2;}))
				throw new Exception("RivaTuner duplicate handling failed.");
			LegacyRivaTuner.AddScheme(legacySchemes,"Test0","DISPLAY2",legacySchemes[1].Data);
			if(legacySchemes.Count!=9)throw new Exception("Different same-name schemes were merged.");
			string unsupported;
			if(LegacyRivaTuner.Decode(new byte[55],out unsupported)!=null || LegacyRivaTuner.Decode(null,out unsupported)!=null)
				throw new Exception("Invalid length or type accepted.");
			if(legacySchemes[5].Values.BrightnessText(CultureInfo.InvariantCulture)!="+4.31%" ||
				legacySchemes[6].Values.BrightnessText(new CultureInfo("da-DK"))!="-4,31%" ||
				Math.Abs(legacySchemes[4].Values.Normalize(0.5)-Math.Pow(0.5,0.25))>1e-10)
				throw new Exception("RivaTuner converted display value or curve failed.");
			// Standard presets keep the exact pre-import operation order.
			Adjustment standard=new Adjustment(5,10,125);
			double expectedStandard=(Math.Pow(0.4,100.0/125)-0.5)*(1.0+10/100.0)+0.5+5/100.0;
			if(standard.Normalize(0.4)!=expectedStandard)throw new Exception("Existing curve changed.");
			HashSet<string> existingNames=new HashSet<string>(new[]{"Gamma4"},StringComparer.OrdinalIgnoreCase);
			if(LegacyRivaTuner.NameProblem("Original",existingNames)==null ||
				LegacyRivaTuner.NameProblem("gamma4",existingNames)==null ||
				LegacyRivaTuner.NameProblem("Gamma4 imported",existingNames)!=null)
				throw new Exception("Import name conflict validation failed.");
			// Simulated Regedit export; never touch the registry or write display state.
			string legacyRoot=@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Unwinder\RivaTuner";
			string schemeSection="["+legacyRoot+@"\Color\Devices\//./DISPLAY1\Schemes]"+Environment.NewLine;
			string secondSection="["+legacyRoot+@"\Color\Devices\//./DISPLAY6\Schemes]"+Environment.NewLine;
			string launcherSection="["+legacyRoot+@"\Launcher\sample]"+Environment.NewLine;
			string binaryText=BitConverter.ToString(legacySchemes[5].Data).Replace('-',',');
			int wrap=binaryText.IndexOf(',',50)+1;
			string continued=binaryText.Substring(0,wrap)+"\\"+Environment.NewLine+"  "+binaryText.Substring(wrap);
			string testSchemeName="Calibration \\ \"example\"";
			string quotedName="\""+testSchemeName.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
			string header="Windows Registry Editor Version 5.00\r\n\r\n";
			string exportText=header+schemeSection+quotedName+"=hex:"+continued+"\r\n\r\n"+
				secondSection+quotedName+"=hex:"+binaryText+"\r\n\r\n"+launcherSection+
				"\"ColorScheme\"="+quotedName+"\r\n\"ColorSchemeType\"=dword:00000000\r\n\"HotKey\"=dword:000b0022\r\n"+
				"\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\OtherVendor]\r\n\"Ignore\"=\"anything\"\r\n";
			List<LegacyRivaTuner.Scheme> parsedBackup=RivaTunerBackup.Parse(exportText);
			if(parsedBackup.Count!=1 || parsedBackup[0].Name!=testSchemeName || parsedBackup[0].Displays.Count!=2 ||
				parsedBackup[0].Values.Brightness!=11 || parsedBackup[0].LinkedHotkey==null ||
				parsedBackup[0].LinkedHotkey.Signature!="6:"+(int)Keys.PageDown)
				throw new Exception("Registry backup parser, escaped name, deduplication or Launcher link failed.");
			List<LegacyRivaTuner.Scheme> nativeViewBackup=RivaTunerBackup.Parse(exportText.Replace(@"\WOW6432Node",""));
			if(nativeViewBackup.Count!=1 || nativeViewBackup[0].LinkedHotkey==null)throw new Exception("32-bit registry export path failed.");
			foreach(string invalid in new[]{header+schemeSection+"\"Test\"=hex:00,gg\r\n",header+schemeSection+"\"Test\"=-\r\n",header+schemeSection+"\"Test\"=hex:00,\\\r\n",header+schemeSection+"\"Test\"=hex:00\r\n\"Test\"=hex:01\r\n"})
			{
				bool rejected=false;try{RivaTunerBackup.Parse(invalid);}catch(InvalidDataException){rejected=true;}
				if(!rejected)throw new Exception("Malformed registry backup accepted.");
			}
			if(RivaTunerBackup.Parse(header+launcherSection+"\"ColorScheme\"=\"Other\"\r\n").Count!=0)
				throw new Exception("Launcher-only backup invented a scheme.");
			string shortcutReason;
			KeyAssignment plain=LegacyRivaTuner.DecodeHotkey(0x00080023,out shortcutReason);
			if(plain==null || plain.Key!=(int)Keys.End || plain.Modifiers!=0 || shortcutReason!=null)
				throw new Exception("Unmodified Launcher shortcut decode failed.");
			uint[] encodedSamples={0x00010078,0x00040078,0x00020078,0x000b0022,0x00000078,0x00070078};
			uint[] expectedModifiers={4,1,2,6,0,7};
			int[] expectedKeys={(int)Keys.F9,(int)Keys.F9,(int)Keys.F9,(int)Keys.PageDown,(int)Keys.F9,(int)Keys.F9};
			for(int sample=0;sample<encodedSamples.Length;sample++)
			{
				KeyAssignment decoded=LegacyRivaTuner.DecodeHotkey(encodedSamples[sample],out shortcutReason);
				if(decoded==null||shortcutReason!=null||decoded.Modifiers!=expectedModifiers[sample]||decoded.Key!=expectedKeys[sample])
					throw new Exception("Launcher modifier conversion failed: "+sample);
			}
			if(LegacyRivaTuner.DecodeHotkey(0x00040073,out shortcutReason)!=null || shortcutReason==null ||
				LegacyRivaTuner.DecodeHotkey(0x0000007b,out shortcutReason)!=null || shortcutReason==null)
				throw new Exception("Blocked Alt+F4 or F12 accepted from RivaTuner.");
			if(LegacyRivaTuner.DecodeHotkey(0x10000023,out shortcutReason)!=null || shortcutReason==null)
				throw new Exception("Unknown shortcut format accepted.");
			Configuration conflictConfig=Configuration.Defaults();
			conflictConfig.OriginalHotkey=new KeyAssignment{Key=(int)Keys.PageDown,Modifiers=6};
			if(!LegacyRivaTuner.HotkeyConflicts(parsedBackup,conflictConfig).ContainsKey(parsedBackup[0]))
				throw new Exception("Existing hotkey conflict not detected.");
			LegacyRivaTuner.AddScheme(parsedBackup,testSchemeName,"DISPLAY9",legacySchemes[4].Data);
			LegacyRivaTuner.AssociateLinks(parsedBackup,new[]{new LegacyRivaTuner.LauncherLink{ColorScheme=testSchemeName,ColorSchemeType=0,HotKey=0x000b0022}});
			if(parsedBackup.Count!=2 || parsedBackup.Exists(delegate(LegacyRivaTuner.Scheme scheme){return scheme.LinkedHotkey!=null||scheme.LinkProblem==null;}))
				throw new Exception("Ambiguous Launcher association accepted.");
			Configuration importedConfig=Configuration.Defaults();
			importedConfig.Version=2;
			Preset importedPreset=LegacyRivaTuner.CreatePreset(legacySchemes[4],"Gamma4",false);
			importedConfig.Presets.Add(importedPreset);
			Preset roundTripLegacy=Storage.Clone(importedConfig).Presets[0];
			if(!roundTripLegacy.RivaTunerCurve || roundTripLegacy.GammaPercent!=400 || roundTripLegacy.Hotkey.Assigned || roundTripLegacy.DisplayId!="primary")
				throw new Exception("Imported preset persistence failed.");
			importedConfig.Version=1;
			bool rejectedLegacyVersion=false;
			try{Storage.Validate(importedConfig);}catch(InvalidDataException){rejectedLegacyVersion=true;}
			if(!rejectedLegacyVersion)throw new Exception("Legacy preset could be silently loaded by an older application.");
			Configuration config=Configuration.Defaults();
			config.Presets.Add(new Preset{Id=Guid.NewGuid().ToString("N"),Name="Example",DisplayId="primary",DisplayLabel="Primary display",Brightness=5,Contrast=5,GammaPercent=115,Hotkey=new KeyAssignment{Modifiers=3,Key=(int)Keys.F9}});
			Configuration roundtrip=Storage.Parse(Storage.Serialize(config));if(roundtrip.Presets.Count!=1||roundtrip.Presets[0].GammaPercent!=115||roundtrip.Presets[0].Hotkey.Key!=(int)Keys.F9)throw new Exception("JSON round-trip failed.");
			string testName="Example \"[{}]\\\\, : ÆØÅ";
			config.Presets[0].Name=testName;
			config.Presets[0].AutoName=true;
			string pretty=Storage.Serialize(config);
			if(!pretty.Contains(Environment.NewLine+"\t") || !pretty.Contains("\"Shortcut\": \"Ctrl + Alt + F9\"") ||
				Storage.Parse(pretty).Presets[0].Name!=testName || !Storage.Parse(pretty).Presets[0].AutoName)
				throw new Exception("Readable configuration formatting failed.");
			Configuration ignoredLabel=Storage.Parse(pretty.Replace("\"Shortcut\": \"Ctrl + Alt + F9\"","\"Shortcut\": \"Not authoritative\""));
			if(ignoredLabel.Presets[0].Hotkey.Signature!="3:"+(int)Keys.F9 ||
				ignoredLabel.Presets[0].Hotkey.Shortcut!="Ctrl + Alt + F9")
				throw new Exception("Readable shortcut label changed the actual key.");
			if(Preset.SuggestedName(new Adjustment(5,-5,120),new CultureInfo("da-DK"))!="BRI: +5%, CON: -5%, GAM: 1,20" ||
				Preset.SuggestedName(new Adjustment(0,0,100),CultureInfo.InvariantCulture)!="BRI: 0%, CON: 0%, GAM: 1.00")
				throw new Exception("Value-based preset naming failed.");
			string oldFormat="{\"Version\":1,\"Theme\":\"System\",\"HotkeysEnabled\":true,\"CloseToTray\":true,\"OriginalHotkey\":{\"Modifiers\":0,\"Key\":0},\"ToggleHotkey\":{\"Modifiers\":0,\"Key\":0},\"Presets\":[]}";
			if(Storage.Parse(oldFormat).Presets.Count!=0 || Storage.Parse(Storage.FormatJson(oldFormat)).Version!=1)
				throw new Exception("Older compact configuration could not be read.");
			string oldPresetFormat=oldFormat.Replace("\"Presets\":[]","\"Presets\":[{\"Id\":\"0123456789abcdef0123456789abcdef\",\"Name\":\"My old preset\",\"DisplayId\":\"primary\",\"DisplayLabel\":\"Primary display\",\"Brightness\":5,\"Contrast\":-5,\"GammaPercent\":120,\"Hotkey\":{\"Modifiers\":0,\"Key\":0}}]");
			Preset legacyPreset=Storage.Parse(oldPresetFormat).Presets[0];
			if(legacyPreset.AutoName||legacyPreset.Name!="My old preset"||legacyPreset.GammaPercent!=120)
				throw new Exception("Existing preset naming or compatibility failed.");
			string generated=Preset.SuggestedName(new Adjustment(0,0,100),CultureInfo.InvariantCulture);
			Configuration nameTest=Configuration.Defaults();
			nameTest.Presets.Add(new Preset{Id="first",Name=generated});
			nameTest.Presets.Add(new Preset{Id="second",Name=generated+" (2)"});
			if(MainForm.UniqueName(nameTest,generated)!=generated+" (3)" ||
				MainForm.UniqueName(nameTest,generated,"first")!=generated)
				throw new Exception("Generated name collision handling failed.");
			if(MainForm.PresetNameProblem(nameTest,"",null)==null ||
				MainForm.PresetNameProblem(nameTest,"original",null)==null ||
				MainForm.PresetNameProblem(nameTest,generated.ToLowerInvariant(),null)==null ||
				MainForm.PresetNameProblem(nameTest,generated,"first")!=null ||
				MainForm.PresetNameProblem(nameTest,"Fresh name",null)!=null)
				throw new Exception("Preset name dialog validation failed.");
			string hdrWarning=DisplaySession.DescribeAdvancedColorExclusions(new[]{"DISPLAY2 (HDR monitor)","DISPLAY3 (Advanced Color monitor)"},1);
			if(!hdrWarning.Contains("HDR not supported") || !hdrWarning.Contains("DISPLAY2") || !hdrWarning.Contains("DISPLAY3") ||
				!hdrWarning.Contains("1 other display(s)") || DisplaySession.DescribeAdvancedColorExclusions(new string[0],0)!="")
				throw new Exception("Excluded display warning generation failed.");
			// Tray content must follow saved names, IDs, list order and the
			// toggle even when no preset has been applied since launch.
			Configuration trayBefore=Configuration.Defaults(),trayAfter=Configuration.Defaults();
			if(MainForm.TrayMenuNeedsRefresh(trayBefore,trayAfter))throw new Exception("Unchanged tray menu marked dirty.");
			trayAfter.Presets.Add(new Preset{Id="first",Name="One"});
			if(!MainForm.TrayMenuNeedsRefresh(trayBefore,trayAfter))throw new Exception("New tray preset not detected.");
			trayBefore.Presets.Add(new Preset{Id="first",Name="One"});
			trayAfter.Presets[0].Name="Renamed";
			if(!MainForm.TrayMenuNeedsRefresh(trayBefore,trayAfter))throw new Exception("Renamed tray preset not detected.");
			trayAfter.Presets[0].Name="One";
			trayBefore.Presets.Add(new Preset{Id="second",Name="Two"});
			trayAfter.Presets.Insert(0,new Preset{Id="second",Name="Two"});
			if(!MainForm.TrayMenuNeedsRefresh(trayBefore,trayAfter))throw new Exception("Reordered tray presets not detected.");
			trayAfter.Presets.Reverse();
			trayAfter.Presets[0].Brightness=10;
			if(MainForm.TrayMenuNeedsRefresh(trayBefore,trayAfter))throw new Exception("Unchanged tray entries unnecessarily rebuilt.");
			trayAfter.HotkeysEnabled=false;
			if(!MainForm.TrayMenuNeedsRefresh(trayBefore,trayAfter))throw new Exception("Tray hotkey toggle change not detected.");
			trayAfter.HotkeysEnabled=true;
			trayAfter.Presets.RemoveAt(0);
			if(!MainForm.TrayMenuNeedsRefresh(trayBefore,trayAfter))throw new Exception("Deleted tray preset not detected.");
			string entry=Storage.FormatLogEntry(new DateTimeOffset(2026,1,1,12,30,0,TimeSpan.FromHours(1)),LogLevel.Warning,"Friendly message\r\nTechnical detail");
			if(!entry.Contains("+01:00 | WARNING | Friendly message") ||
				!entry.Contains(Environment.NewLine+new string(' ',entry.IndexOf("Friendly message",StringComparison.Ordinal))+"Technical detail"))
				throw new Exception("Readable log formatting failed.");
			if(!Storage.IsProtectedExportPath(Storage.ConfigPath) || !Storage.IsProtectedExportPath(Storage.BackupPath) ||
				!Storage.IsProtectedExportPath(Storage.LogPath) || !Storage.IsProtectedExportPath(Storage.PreviousLogPath) ||
				!Storage.IsProtectedExportPath(Path.Combine(Storage.RecoveryFolder,"test.txt")) ||
				Storage.IsProtectedExportPath(Path.Combine(Storage.Folder,"export.json")))
				throw new Exception("Export file protection failed.");
			foreach(KeyAssignment blocked in new[]{new KeyAssignment{Modifiers=1,Key=(int)Keys.F4},new KeyAssignment{Modifiers=2,Key=(int)Keys.Tab},new KeyAssignment{Modifiers=6,Key=(int)Keys.Tab},new KeyAssignment{Modifiers=2,Key=(int)Keys.F12},new KeyAssignment{Modifiers=8,Key=(int)Keys.A}})
				if(HotkeyRules.Block(blocked)==null)throw new Exception("Blocked hotkey allowed: "+blocked);
			if(HotkeyRules.Warning(new KeyAssignment{Modifiers=2,Key=(int)Keys.C})==null||HotkeyRules.Warning(new KeyAssignment{Modifiers=3,Key=(int)Keys.D2})==null||HotkeyRules.Warning(new KeyAssignment{Modifiers=3,Key=(int)Keys.F9})!=null)throw new Exception("Shortcut warning rules failed.");
			if(HotkeyRules.KeyName(Keys.Next)!="Page Down" || HotkeyRules.KeyName(Keys.Prior)!="Page Up" ||
				HotkeyRules.KeyName(Keys.Back)!="Backspace" || HotkeyRules.KeyName(Keys.Return)!="Enter" ||
				HotkeyRules.KeyName(Keys.D0)!="0" || HotkeyRules.KeyName(Keys.NumPad0)!="Numpad 0" ||
				HotkeyRules.KeyName(Keys.F12)!="F12" ||
				new KeyAssignment{Modifiers=6,Key=(int)Keys.Next}.ToString()!="Ctrl + Shift + Page Down")
				throw new Exception("Hotkey display names failed.");
			foreach(Keys supportedKey in HotkeyRules.KeysList())
				if(string.IsNullOrEmpty(HotkeyRules.KeyName(supportedKey))) throw new Exception("Missing hotkey display name.");
			// Both edited keys are compared against the proposed values, not the
			// old assignments. Verify swapping, collisions and unassigned keys.
			config.OriginalHotkey=new KeyAssignment{Modifiers=3,Key=(int)Keys.F11};
			config.ToggleHotkey=new KeyAssignment{Modifiers=3,Key=(int)Keys.F10};
			Preset selectedPreset=config.Presets[0];
			List<HotkeyManager.Binding> existing=HotkeyManager.Bindings(config);
			if(HotkeyManager.ConflictForEdit(selectedPreset.Id,config.ToggleHotkey,selectedPreset.Hotkey,"Toggle hotkeys",existing)!=null ||
				HotkeyManager.ConflictForEdit(selectedPreset.Id,selectedPreset.Hotkey,config.ToggleHotkey,selectedPreset.Name,existing)!=null ||
				HotkeyManager.ConflictForEdit(selectedPreset.Id,selectedPreset.Hotkey,selectedPreset.Hotkey,"Toggle hotkeys",existing)==null ||
				HotkeyManager.ConflictForEdit(selectedPreset.Id,config.OriginalHotkey,config.ToggleHotkey,"Toggle hotkeys",existing)==null ||
				HotkeyManager.ConflictForEdit(selectedPreset.Id,new KeyAssignment(),new KeyAssignment(),"Toggle hotkeys",existing)!=null)
				throw new Exception("Combined hotkey editor conflict checks failed.");
			config.OriginalHotkey=new KeyAssignment{Modifiers=3,Key=(int)Keys.F9};bool duplicateRejected=false;
			try{Storage.Validate(config);}catch(InvalidDataException){duplicateRejected=true;}
			if(!duplicateRejected)throw new Exception("Duplicate shortcut accepted.");
			return "PASS: neutral ramp, recovery encoding, adjustment directions, bounded monotonic curves, configuration round-trip, blocked/unsafe keys, duplicate detection, keyboard-friendly names, combined hotkey assignment checks, readable JSON/log formatting, value-based names, export file protection, eight RivaTuner samples, duplicate/conflict rules, compatible-curve persistence, scrollable viewport sizing, registry backup parsing, Launcher link/conflict checks, tray menu refresh rules, preset name validation, named HDR exclusion messages, shared slider scale, extended native settings, tonal-range rejection and system-directory-only native DLL import policy. No display or registry settings were changed.";
		}

		private static void Run(bool startInTray)
		{
			if(Thread.CurrentThread.GetApartmentState()!=ApartmentState.STA)throw new InvalidOperationException("Display Preset Manager requires an STA user-interface thread.");
			Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
			Theme.LoadSavedPreference();
			bool firstInstance;
			using(Mutex singleton=new Mutex(true,@"Local\DisplayPresetManager.v1",out firstInstance))
			{
				if(!firstInstance){MessageDialog.Show("Display Preset Manager is already running. Check the system tray.","Display Preset Manager");return;}
				try
				{
					Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
					Storage.Log("Starting Display Preset Manager "+Assembly.GetExecutingAssembly().GetName().Version.ToString(3)+(startInTray?" (tray startup)":" (interactive startup)"));
					// Keep the proof-of-concept mutex held for the complete session.
					bool testGuardCreated;
					using(Mutex testGuard=new Mutex(true,@"Local\DisplayPresetManager.ProofOfConcept",out testGuardCreated))
					{
						if(!testGuardCreated)throw new InvalidOperationException("Close the hardware test completely before launching this version.");
						try
						{
							Process[] riva=Process.GetProcessesByName("RivaTuner");bool running=riva.Length>0;foreach(Process process in riva)process.Dispose();
							if(running)throw new InvalidOperationException("RivaTuner is still running. Close it completely (including its system tray icon) before using Display Preset Manager.");
							List<Native.Target> targets=Native.FindTargets();bool unknown=targets.Exists(delegate(Native.Target target){return target.ColorState=="Color mode unknown";});
							bool allowUnknown=false;
							if(unknown)
							{
								allowUnknown=MessageDialog.Show("Windows could not verify SDR mode on at least one display. The gamma ramp API is not suitable for HDR/Advanced Color.\r\n\r\nIf you have manually confirmed HDR, Auto HDR and Advanced Color are off on these displays, choose Yes to include them. Otherwise choose No to exclude unknown displays.", "Verify SDR display mode",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
							}
							bool recovered;
							if(!Recovery.RecoverPending(allowUnknown,out recovered))return;
							// DisplaySession enumerates the currently connected displays
							// again and captures fresh baselines only after recovery succeeds.
							Configuration configuration=Storage.LoadInteractive(); Theme.Preference=configuration.Theme; DisplaySession displaySession=new DisplaySession(allowUnknown);
							Icon icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)??(Icon)SystemIcons.Application.Clone();
							using(icon)
							using(MainForm window=new MainForm(configuration,displaySession,new StartupRegistration(),icon,recovered))
							{
								if(!startInTray)Application.Run(window);
								else
								{
									// A context without a MainForm prevents Application.Run
									// from automatically showing the window before hiding it.
									using(ApplicationContext context=new ApplicationContext())
									{
										window.FormClosed+=delegate{context.ExitThread();};
										window.InitializeForTray();
										Storage.Log("Tray startup ready; main window was not shown.");
										Application.Run(context);
									}
								}
							}
						}
						finally{testGuard.ReleaseMutex();}
					}
				}
				catch(Exception error)
				{
					Storage.Log("Application stopped.\r\nTechnical detail: "+error,LogLevel.Error);
					MessageDialog.Show("Display Preset Manager could not continue. No new adjustment will be attempted.\r\n\r\nTechnical detail: "+error.Message+"\r\n\r\nConfiguration and recovery folder: "+Storage.Folder,"Display Preset Manager",MessageBoxButtons.OK,MessageBoxIcon.Error);
				}
				finally{singleton.ReleaseMutex();}
			}
		}
	}
}

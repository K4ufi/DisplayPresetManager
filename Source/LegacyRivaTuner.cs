// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DisplayPresetManager
{
	internal static class LegacyRivaTuner
	{
		internal const string RootPath=@"SOFTWARE\Unwinder\RivaTuner";
		private static readonly byte[] ClassicTail={3,0,0,0,0,2,2,2,0,0,255,255,0,0,255,255,0,0,255,255};

		internal sealed class Scheme
		{
			internal string Name, Unsupported;
			internal byte[] Data;
			internal Adjustment Values;
			internal KeyAssignment LinkedHotkey;
			internal string LinkProblem;
			internal bool HasLinkedHotkey;
			internal readonly List<string> Displays=new List<string>();
			internal string SourceName { get { return string.IsNullOrEmpty(Name)?"(Unnamed)":Name; } }
			internal string DisplayNames { get { return string.Join(", ",Displays.ToArray()); } }
		}

		internal sealed class LauncherLink
		{
			internal string ColorScheme;
			internal uint? ColorSchemeType,HotKey;
		}

		// The DISPLAY suffix is not a permanent physical-monitor identifier.
		// Only a unique scheme variant with a unique classic Launcher shortcut
		// can be associated automatically.
		internal static void AssociateLinks(List<Scheme> schemes,IEnumerable<LauncherLink> links)
		{
			List<LauncherLink> entries=links.ToList();
			foreach(Scheme scheme in schemes)
			{
				scheme.LinkedHotkey=null;scheme.LinkProblem=null;scheme.HasLinkedHotkey=false;
				List<LauncherLink> matches=entries.Where(delegate(LauncherLink link)
				{
					return !string.IsNullOrEmpty(link.ColorScheme) && link.ColorScheme.Equals(scheme.Name,StringComparison.OrdinalIgnoreCase) && link.HotKey.HasValue && link.HotKey.Value!=0;
				}).ToList();
				if(matches.Count==0)continue;
				scheme.HasLinkedHotkey=true;
				if(schemes.Count(delegate(Scheme other){return other.Name.Equals(scheme.Name,StringComparison.OrdinalIgnoreCase);})!=1)
				{
					scheme.LinkProblem="More than one scheme uses this name; the Launcher association is ambiguous.";continue;
				}
				if(matches.Any(delegate(LauncherLink link){return link.ColorSchemeType!=0;}))
				{
					scheme.LinkProblem="Launcher color scheme type is missing or unsupported.";continue;
				}
				uint[] codes=matches.Select(delegate(LauncherLink link){return link.HotKey.Value;}).Distinct().ToArray();
				if(codes.Length!=1)
				{
					scheme.LinkProblem="Multiple different Launcher hotkeys are linked to this scheme.";continue;
				}
				string reason;
				scheme.LinkedHotkey=DecodeHotkey(codes[0],out reason);
				scheme.LinkProblem=reason;
			}
		}

		internal static KeyAssignment DecodeHotkey(uint encoded,out string reason)
		{
			reason=null;
			if(encoded==0)return new KeyAssignment();
			uint flags=encoded>>16;
			int key=(int)(encoded&0xffff);
			// RivaTuner 2.24 calibration: navigation keys use extended flag 8;
			// Shift+F9=00010078, Alt+F9=00040078, Ctrl+Shift+Page Down=000B0022.
			// Thus Ctrl is flag 2. Translate the legacy modifier bits into
			// RegisterHotKey's different Alt/Shift mask. The extended-key bit
			// does not represent a modifier in RegisterHotKey.
			if((flags&~15u)!=0 || key<1 || key>255)
			{
				reason="This RivaTuner shortcut format is not supported. Assign it manually after importing.";return null;
			}
			uint modifiers=((flags&1u)!=0?4u:0u)|((flags&2u)!=0?2u:0u)|((flags&4u)!=0?1u:0u);
			KeyAssignment assignment=new KeyAssignment{Key=key,Modifiers=modifiers};
			reason=HotkeyRules.Block(assignment);
			return reason==null?assignment:null;
		}
		internal static Dictionary<Scheme,string> HotkeyConflicts(IEnumerable<Scheme> selection,Configuration configuration)
		{
			Dictionary<Scheme,string> problems=new Dictionary<Scheme,string>();
			List<Scheme> selected=selection.Where(delegate(Scheme scheme){return scheme.LinkedHotkey!=null&&scheme.LinkedHotkey.Assigned;}).ToList();
			List<HotkeyManager.Binding> existing=HotkeyManager.Bindings(configuration);
			foreach(Scheme scheme in selected)
			{
				HotkeyManager.Binding conflict=existing.Find(delegate(HotkeyManager.Binding binding){return binding.Assignment.Assigned&&binding.Assignment.Signature==scheme.LinkedHotkey.Signature;});
				if(conflict!=null)problems[scheme]="Already assigned to "+conflict.Name+".";
				else if(selected.Count(delegate(Scheme other){return other.LinkedHotkey.Signature==scheme.LinkedHotkey.Signature;})>1)
					problems[scheme]="More than one selected preset uses this shortcut.";
			}
			return problems;
		}

		// Calibration: eight RivaTuner 2.24 all-channel classic-mode samples.
		// Do not interpret RGB-specific/custom curves or an unknown record layout.
		internal static Adjustment Decode(byte[] data,out string unsupported)
		{
			unsupported=null;
			if(data==null || data.Length!=56 || !data.Skip(36).SequenceEqual(ClassicTail))
			{
				unsupported="Unsupported scheme format."; return null;
			}
			int[] values=new int[9];
			for(int index=0;index<9;index++)
			{
				int offset=index*4;
				values[index]=unchecked(data[offset]|(data[offset+1]<<8)|(data[offset+2]<<16)|(data[offset+3]<<24));
			}
			for(int index=0;index<9;index+=3)
				if(values[index]!=values[index+1] || values[index]!=values[index+2])
				{
					unsupported="Separate RGB channel settings are not supported."; return null;
				}
			int brightness=values[0],contrast=values[3],storedGamma=values[6];
			if(brightness < -125 || brightness > 125 || contrast < -82 || contrast > 82 || storedGamma < 0 || storedGamma > 100)
			{
				unsupported="Scheme values are outside the supported ranges."; return null;
			}
			int gamma=storedGamma<=50?50+storedGamma:100+(storedGamma-50)*10;
			return new Adjustment(brightness,contrast,gamma,true);
		}

		internal static void AddScheme(List<Scheme> schemes,string name,string display,byte[] data)
		{
			// Compare data byte for byte, and only deduplicate records with the
			// same case-insensitive scheme name. Different variants remain visible.
			Scheme match=schemes.Find(delegate(Scheme existing)
			{
				return existing.Name.Equals(name,StringComparison.OrdinalIgnoreCase) && data!=null &&
					existing.Data!=null && existing.Data.SequenceEqual(data);
			});
			if(match!=null)
			{
				if(!match.Displays.Contains(display))match.Displays.Add(display);
				return;
			}
			string reason;
			Adjustment values=Decode(data,out reason);
			Scheme scheme=new Scheme{Name=name,Data=data,Values=values,Unsupported=reason};
			scheme.Displays.Add(display);
			schemes.Add(scheme);
		}

		internal static List<Scheme> ReadSchemes()
		{
			List<Scheme> schemes=new List<Scheme>();
			int scanned=0;
			using(RegistryKey machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry32))
			using(RegistryKey devices=machine.OpenSubKey(RootPath+@"\Color\Devices",false))
			{
				if(devices==null)return schemes;
				foreach(string device in devices.GetSubKeyNames().OrderBy(delegate(string name){return name;},StringComparer.OrdinalIgnoreCase))
				{
					if(!Regex.IsMatch(device,@"\A//\./DISPLAY[0-9]+\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))continue;
					using(RegistryKey key=devices.OpenSubKey(device+@"\Schemes",false))
					{
						if(key==null)continue;
						foreach(string name in key.GetValueNames())
						{
							if(++scanned>5000)throw new InvalidDataException("More than 5,000 RivaTuner scheme records were found. No presets were imported.");
							byte[] data=key.GetValueKind(name)==RegistryValueKind.Binary?key.GetValue(name) as byte[]:null;
							AddScheme(schemes,name,device.Substring(4),data);
						}
					}
				}
			}
			List<LauncherLink> links=new List<LauncherLink>();
			using(RegistryKey machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry32))
			using(RegistryKey launcher=machine.OpenSubKey(RootPath+@"\Launcher",false))
			{
				if(launcher!=null)foreach(string entry in launcher.GetSubKeyNames())
				{
					if(links.Count>=5000)throw new InvalidDataException("Too many RivaTuner Launcher entries.");
					using(RegistryKey key=launcher.OpenSubKey(entry,false))
					{
						if(key==null)continue;
						object type=key.GetValue("ColorSchemeType"),hotkey=key.GetValue("HotKey");
						links.Add(new LauncherLink{
							ColorScheme=key.GetValue("ColorScheme",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string,
							ColorSchemeType=(type is int)?(uint?)unchecked((uint)(int)type):null,
							HotKey=(hotkey is int)?(uint?)unchecked((uint)(int)hotkey):null});
					}
				}
			}
			AssociateLinks(schemes,links);
			return schemes.OrderBy(delegate(Scheme scheme){return scheme.Name;},StringComparer.OrdinalIgnoreCase).ToList();
		}

		internal static Preset CreatePreset(Scheme scheme,string name,bool autoName)
		{
			if(scheme.Values==null)throw new InvalidOperationException("Unsupported scheme cannot be imported.");
			Adjustment values=scheme.Values;
			return new Preset{Id=Guid.NewGuid().ToString("N"),Name=name,AutoName=autoName,DisplayId="primary",DisplayLabel="Primary display",
				Brightness=values.Brightness,Contrast=values.Contrast,GammaPercent=values.GammaPercent,RivaTunerCurve=true,Hotkey=new KeyAssignment()};
		}
		internal static string NameProblem(string name, ISet<string> existing)
		{
			if(!Storage.ValidName(name))return "Choose a non-empty name of up to 64 characters. Original is protected.";
			if(existing.Contains(name))return "A preset with this name already exists. Choose a different name.";
			return null;
		}
	}

	internal sealed class RivaTunerImportDialog : Form
	{
		private const int HotkeyColumn=6,NewNameColumn=7;
		private readonly DataGridView grid=new DataGridView();
		private readonly CheckBox importLinkedHotkeys=new ThemedCheckBox{Text="Import linked hotkeys",Dock=DockStyle.Fill};
		private Dictionary<LegacyRivaTuner.Scheme,string> keyConflicts=new Dictionary<LegacyRivaTuner.Scheme,string>();
		private readonly ComboBox naming=new ThemedDropDown{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
		private readonly Label feedback=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Tag="muted"};
		private readonly ThemedButton importButton;
		private readonly Configuration config;
		private bool updating;
		internal List<Preset> Result { get; private set; }

		internal RivaTunerImportDialog(List<LegacyRivaTuner.Scheme> schemes,Configuration config,bool dark,string sourceDescription)
		{
			this.config=config; Result=new List<Preset>();
			Text="Import RivaTuner presets — "+sourceDescription; StartPosition=FormStartPosition.CenterParent;
			Font=new Font("Segoe UI",10); AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
			ClientSize=new Size(1180,590); MinimumSize=new Size(990,500); MinimizeBox=false; ShowInTaskbar=false;
			TableLayoutPanel layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=6};
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute,49));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute,56));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
			layout.Controls.Add(new Label{Text="Select the presets to import. Choose a naming style or edit the new names.\r\nImported presets target the primary display. Existing shortcuts and presets are protected.",Dock=DockStyle.Fill},0,0);

			TableLayoutPanel options=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=Padding.Empty};
			options.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,115));
			options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
			options.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,108));
			options.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,108));
			options.Controls.Add(new Label{Text="Preset names",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,0);
			naming.Items.AddRange(new object[]{"Display Preset Manager default names","RivaTuner preset names"});
			naming.SelectedIndex=0;
			options.Controls.Add(naming,1,0);
			ThemedButton selectAll=Theme.Button("Select all",102,delegate{SelectAll(true);});
			ThemedButton clear=Theme.Button("Clear all",102,delegate{SelectAll(false);});
			options.Controls.Add(selectAll,2,0);options.Controls.Add(clear,3,0);layout.Controls.Add(options,0,1);
			importLinkedHotkeys.Checked=false;
			importLinkedHotkeys.Enabled=schemes.Any(delegate(LegacyRivaTuner.Scheme scheme){return scheme.Values!=null&&scheme.LinkedHotkey!=null&&scheme.LinkedHotkey.Assigned;});
			layout.Controls.Add(importLinkedHotkeys,0,2);

			grid.Dock=DockStyle.Fill;grid.ShowCellToolTips=true;grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;
			grid.AllowUserToResizeRows=false;grid.RowHeadersWidth=26;grid.RowHeadersVisible=true;
			grid.SelectionMode=DataGridViewSelectionMode.CellSelect;
			grid.MultiSelect=false;grid.AutoGenerateColumns=false;grid.EditMode=DataGridViewEditMode.EditOnEnter;
			grid.RowTemplate.Height=32;grid.ColumnHeadersHeight=34;grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
			grid.EnableHeadersVisualStyles=false;grid.BorderStyle=BorderStyle.None;
			grid.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText="Import",Width=62,SortMode=DataGridViewColumnSortMode.NotSortable});
			AddColumn("RivaTuner preset",140,true);AddColumn("Source",103,true);
			AddColumn("Brightness",90,true);AddColumn("Contrast",80,true);AddColumn("Gamma",72,true); AddColumn("Linked hotkey",150,true);
			DataGridViewTextBoxColumn newName=AddColumn("New preset name (editable)",250,false);
			newName.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;newName.MinimumWidth=160;newName.MaxInputLength=64;
			grid.Columns[3].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
			grid.Columns[4].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
			grid.Columns[5].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
			foreach(LegacyRivaTuner.Scheme scheme in schemes)
			{
				Adjustment values=scheme.Values;
				int index=grid.Rows.Add(false,scheme.SourceName,scheme.DisplayNames,
					values==null?"—":values.BrightnessText(CultureInfo.CurrentCulture),
					values==null?"—":values.Contrast.ToString("+0;-0;0",CultureInfo.CurrentCulture)+"%",
					values==null?"—":(values.GammaPercent/100.0).ToString("F2"),ShortcutLabel(scheme),values==null?scheme.Unsupported:Preset.SuggestedName(values,CultureInfo.CurrentCulture));
				DataGridViewRow row=grid.Rows[index];row.Tag=scheme;
				row.Cells[2].ToolTipText=scheme.DisplayNames;
				if(values==null)
				{
					row.ReadOnly=true; row.Cells[NewNameColumn].ToolTipText=scheme.Unsupported;row.ErrorText=scheme.Unsupported;
					row.DefaultCellStyle.ForeColor=ThemePalette.Muted(dark);
				}
			}
			StyleGrid(dark);
			SurfaceCard card=new SurfaceCard{Dock=DockStyle.Fill,Padding=new Padding(8),Margin=new Padding(0,4,0,4)};
			card.Controls.Add(grid);layout.Controls.Add(card,0,3);
			layout.Controls.Add(feedback,0,4);
			FlowLayoutPanel actions=Theme.Flow();actions.FlowDirection=FlowDirection.RightToLeft;
			importButton=Theme.Button("Import",108,delegate{FinishImport();});importButton.Primary=true;
			ThemedButton cancel=Theme.Button("Cancel",108,delegate{DialogResult=DialogResult.Cancel;});cancel.DialogResult=DialogResult.Cancel;
			actions.Controls.Add(importButton);actions.Controls.Add(cancel);layout.Controls.Add(actions,0,5);
			CancelButton=cancel; Theme.AttachLayout(this,layout,new Size(990,500));
			Load+=delegate
			{
				using(Graphics graphics=grid.CreateGraphics())
				{
					float scaleX=graphics.DpiX/96f,scaleY=graphics.DpiY/96f;
					int[] logicalWidths={62,140,103,90,80,72,150};
					for(int column=0;column<logicalWidths.Length;column++)
						grid.Columns[column].Width=(int)Math.Round(logicalWidths[column]*scaleX);
					grid.Columns[NewNameColumn].MinimumWidth=(int)Math.Round(160*scaleX);
					grid.RowHeadersWidth=(int)Math.Round(26*scaleX);
					grid.ColumnHeadersHeight=(int)Math.Round(34*scaleY);
					grid.RowTemplate.Height=(int)Math.Round(32*scaleY);
					foreach(DataGridViewRow row in grid.Rows)row.Height=grid.RowTemplate.Height;
				}
			};

			naming.SelectedIndexChanged+=delegate{ResetNames();};
			importLinkedHotkeys.CheckedChanged+=delegate{UpdateValidation();};
			grid.CurrentCellDirtyStateChanged+=delegate
			{
				if(grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
			};
			grid.CellValueChanged+=delegate(object sender,DataGridViewCellEventArgs arguments)
			{
				if(arguments.ColumnIndex==0 || arguments.ColumnIndex==NewNameColumn)UpdateValidation();
			};
			grid.CellEndEdit+=delegate{UpdateValidation();};
			grid.EditingControlShowing+=delegate(object sender,DataGridViewEditingControlShowingEventArgs arguments)
			{
				arguments.Control.BackColor=ThemePalette.Input(dark); arguments.Control.ForeColor=ThemePalette.Text(dark);
				TextBox editor=arguments.Control as TextBox;
				if(editor!=null)
				{
					editor.TextChanged-=NameEdited;
					editor.TextChanged+=NameEdited;
				}
			};
			UpdateValidation();
		}
		private DataGridViewTextBoxColumn AddColumn(string label,int width,bool readOnly)
		{
			DataGridViewTextBoxColumn column=new DataGridViewTextBoxColumn{HeaderText=label,Width=width,ReadOnly=readOnly,SortMode=DataGridViewColumnSortMode.NotSortable};
			grid.Columns.Add(column);return column;
		}
		private void StyleGrid(bool dark)
		{
			grid.BackgroundColor=ThemePalette.Card(dark);grid.GridColor=ThemePalette.Border(dark);
			Color selectedText=SystemInformation.HighContrast?SystemColors.HighlightText:ThemePalette.Text(dark);
			grid.DefaultCellStyle=new DataGridViewCellStyle{BackColor=ThemePalette.Card(dark),ForeColor=ThemePalette.Text(dark),SelectionBackColor=ThemePalette.Selection(dark),SelectionForeColor=selectedText};
			grid.Columns[NewNameColumn].DefaultCellStyle.BackColor=ThemePalette.Input(dark);
			grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=ThemePalette.Input(dark),ForeColor=ThemePalette.Text(dark),SelectionBackColor=ThemePalette.Input(dark),SelectionForeColor=ThemePalette.Text(dark),Alignment=DataGridViewContentAlignment.MiddleLeft};
			grid.RowHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=ThemePalette.Card(dark),ForeColor=ThemePalette.Text(dark),SelectionBackColor=ThemePalette.Selection(dark),SelectionForeColor=selectedText};
		}
		private void ResetNames()
		{
			grid.EndEdit();updating=true;
			try
			{
				foreach(DataGridViewRow row in grid.Rows)
				{
					LegacyRivaTuner.Scheme scheme=(LegacyRivaTuner.Scheme)row.Tag;
					if(scheme.Values!=null)row.Cells[NewNameColumn].Value=naming.SelectedIndex==1?scheme.SourceName:Preset.SuggestedName(scheme.Values,CultureInfo.CurrentCulture);
				}
			}
			finally{updating=false;}
			UpdateValidation();
		}
		private void SelectAll(bool selected)
		{
			grid.EndEdit(); updating=true;
			try
			{
				foreach(DataGridViewRow row in grid.Rows)
					row.Cells[0].Value=selected && ((LegacyRivaTuner.Scheme)row.Tag).Values!=null;
			}
			finally{updating=false;}
			UpdateValidation();
		}
		private static string ShortcutLabel(LegacyRivaTuner.Scheme scheme)
		{
			if(scheme.LinkedHotkey!=null&&scheme.LinkedHotkey.Assigned)return scheme.LinkedHotkey.ToString();
			return scheme.HasLinkedHotkey?"Not supported":"Not assigned";
		}
		private static bool Selected(DataGridViewRow row) { return row.Cells[0].Value is bool && (bool)row.Cells[0].Value; }
		private void NameEdited(object sender,EventArgs arguments) { UpdateValidation(); }
		private string RowName(DataGridViewRow row)
		{
			if(grid.IsCurrentCellInEditMode && grid.CurrentCell==row.Cells[NewNameColumn])
				return Convert.ToString(row.Cells[NewNameColumn].EditedFormattedValue,CultureInfo.CurrentCulture);
			return Convert.ToString(row.Cells[NewNameColumn].Value,CultureInfo.CurrentCulture);
		}
		private bool UpdateValidation()
		{
			if(updating)return false;
			HashSet<string> names=new HashSet<string>(config.Presets.Select(delegate(Preset preset){return preset.Name;}),StringComparer.OrdinalIgnoreCase);
			int selected=0,problems=0,unsupported=0;
			foreach(DataGridViewRow row in grid.Rows)
			{
				LegacyRivaTuner.Scheme scheme=(LegacyRivaTuner.Scheme)row.Tag;
				if(scheme.Values==null){unsupported++;row.ErrorText=scheme.Unsupported;continue;}
				row.ErrorText="";row.Cells[NewNameColumn].ToolTipText="";
				if(!Selected(row))continue;
				selected++;
				string name=RowName(row);
				string reason=LegacyRivaTuner.NameProblem(name,names);
				if(reason!=null){row.ErrorText=reason;row.Cells[NewNameColumn].ToolTipText=reason;problems++;}
				else {names.Add(name);row.Cells[NewNameColumn].ToolTipText="";}
			}
			// Mark all members of a selected duplicate group, not just the last.
			foreach(var group in grid.Rows.Cast<DataGridViewRow>().Where(delegate(DataGridViewRow row){return Selected(row) && ((LegacyRivaTuner.Scheme)row.Tag).Values!=null;}).GroupBy(delegate(DataGridViewRow row){return RowName(row);},StringComparer.OrdinalIgnoreCase))
				if(group.Count()>1)foreach(DataGridViewRow row in group)
				{
					if(row.ErrorText.Length==0)problems++;
					row.ErrorText="Selected presets have the same name. Rename one of them.";
					row.Cells[NewNameColumn].ToolTipText=row.ErrorText;
				}
			List<LegacyRivaTuner.Scheme> selection=grid.Rows.Cast<DataGridViewRow>().Where(Selected).Select(delegate(DataGridViewRow row){return (LegacyRivaTuner.Scheme)row.Tag;}).Where(delegate(LegacyRivaTuner.Scheme scheme){return scheme.Values!=null;}).ToList();
			keyConflicts=LegacyRivaTuner.HotkeyConflicts(selection,config);
			int omitted=0;
			foreach(DataGridViewRow row in grid.Rows)
			{
				LegacyRivaTuner.Scheme scheme=(LegacyRivaTuner.Scheme)row.Tag;
				string conflict;
				keyConflicts.TryGetValue(scheme,out conflict);
				string reason=scheme.LinkProblem??conflict;
				row.Cells[HotkeyColumn].Value=ShortcutLabel(scheme)+(conflict==null?"":" (conflict)");
				row.Cells[HotkeyColumn].ToolTipText=reason??(scheme.LinkedHotkey==null?"":HotkeyRules.Warning(scheme.LinkedHotkey)??"");
				if(Selected(row)&&scheme.Values!=null&&scheme.HasLinkedHotkey&&reason!=null)omitted++;
			}
			int remaining=100-config.Presets.Count;
			bool valid=selected>0 && problems==0 && selected<=remaining;
			importButton.Enabled=valid;
			string message=selected==0?"Select at least one supported preset.":
				problems>0?"Rename the selected presets marked with an error. Names must be unique.":
				selected>remaining?"Too many selected. You can import up to "+remaining+" more preset(s).":
				selected+" preset(s) ready to import. Nothing will be applied.";
			if(importLinkedHotkeys.Checked && omitted>0) message+=" "+omitted+" linked shortcut(s) cannot be imported.";
			if(unsupported>0)message+=" "+unsupported+" unsupported scheme(s) cannot be imported.";
			feedback.Text=message;
			return valid;
		}
		private void FinishImport()
		{
			if(!grid.EndEdit() || !UpdateValidation())return;
			List<Preset> result=new List<Preset>();
			List<string> warnings=new List<string>(),skipped=new List<string>();
			foreach(DataGridViewRow row in grid.Rows)
			{
				if(!Selected(row))continue;
				LegacyRivaTuner.Scheme scheme=(LegacyRivaTuner.Scheme)row.Tag;
				string name=RowName(row);
				bool automatic=naming.SelectedIndex==0 && name==Preset.SuggestedName(scheme.Values,CultureInfo.CurrentCulture);
				Preset preset=LegacyRivaTuner.CreatePreset(scheme,name,automatic);
				if(importLinkedHotkeys.Checked&&scheme.HasLinkedHotkey)
				{
					string problem;
					keyConflicts.TryGetValue(scheme,out problem);
					problem=scheme.LinkProblem??problem;
					if(problem!=null||scheme.LinkedHotkey==null)
						skipped.Add(name+": "+(problem??"Shortcut not supported."));
					else
					{
						preset.Hotkey=new KeyAssignment{Key=scheme.LinkedHotkey.Key,Modifiers=scheme.LinkedHotkey.Modifiers};
						string warning=HotkeyRules.Warning(preset.Hotkey);
						if(warning!=null)warnings.Add(name+" ("+preset.Hotkey+"): "+warning);
					}
				}
				result.Add(preset);
			}
			if(skipped.Count>0||warnings.Count>0)
			{
				string message="Review the linked shortcuts before importing.";
				string newline=Environment.NewLine;
				if(skipped.Count>0)message+=newline+newline+"These shortcuts will be left unassigned:"+newline+string.Join(newline,skipped.ToArray());
				if(warnings.Count>0)message+=newline+newline+"These shortcuts may interfere with other applications or games:"+newline+string.Join(newline,warnings.ToArray());
				message+=newline+newline+"Import the selected presets and remaining shortcuts?";
				if(MessageDialog.Show(this,message,"Import RivaTuner presets",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
			}
			foreach(string notice in skipped)Storage.Log("RivaTuner shortcut not imported: "+notice,LogLevel.Warning);
			Result=result;DialogResult=DialogResult.OK;
		}
	}

}

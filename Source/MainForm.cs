// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DisplayPresetManager
{
	internal sealed class MainForm : Form
	{
		private sealed class Row
		{
			public string Id, Name;
			public override string ToString() { return Name; }
		}
		private sealed class DisplayChoice
		{
			public string Id, Label;
			public override string ToString() { return Label; }
		}
		private readonly DisplaySession session;
		private Configuration config;
		private readonly StartupRegistration startup;
		private readonly Icon appIcon;
		private readonly HotkeyManager hotkeys;
		private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 64, BorderStyle = BorderStyle.None };
		private readonly ComboBox display = new ThemedDropDown { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
		private readonly TrackBar brightness = new ThemedTrackBar(), contrast = new ThemedTrackBar(), gamma = new ThemedTrackBar();
		private readonly Label brightnessLabel = new Label(), contrastLabel = new Label(), gammaLabel = new Label();
		private readonly Label heading = new Label(), targetLabel = new Label(), state = new Label(), status = new Label(), previewLabel = new Label(), keyLabel = new Label(), toggleKeyLabel = new Label();
		private readonly ThemedButton apply, keep, revert, rename, duplicate, delete, up, down, assign;
		private readonly ThemedSwitch toggle;
		private readonly NotifyIcon tray = new NotifyIcon();
		private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
		private readonly ContextMenuStrip settingsMenu = new ContextMenuStrip();
		private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 100 };
		private readonly Stopwatch clock = Stopwatch.StartNew();
		private readonly ToolTip tips = new ToolTip();
		private int hoveredPresetIndex=-1;
		private DisplaySession.Preview preview;
		private string previewPresetId;
		private long nextApply, deadline;
		private bool pending, suppress, ready, exitRequested, editing, applyingTheme, disposed, displayChanged;
		private bool dark, appliedHighContrast, rivaTunerSliders, trayMenuDirty;
		private int[] appliedThemeColors;
		private string registrationWarning = "";
		private readonly string titleText = "Display Preset Manager";

		internal MainForm(Configuration settings, DisplaySession session, StartupRegistration startup, Icon icon, bool recoveredAtStartup)
		{
			this.config = settings; this.session = session; this.startup = startup; this.appIcon = icon;
			hotkeys = new HotkeyManager(this);
			Text = titleText; Icon = icon; Font = new Font("Segoe UI", 10); AutoScaleDimensions = new SizeF(96,96); AutoScaleMode = AutoScaleMode.Dpi;
			StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(980,692); MinimumSize = Size; DoubleBuffered = true;
			TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 2 };
			root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
			root.RowStyles.Add(new RowStyle(SizeType.Absolute,64));

			// Secondary actions live in one accessible, keyboard-operable gear menu.
			settingsMenu.Font = Font;
			settingsMenu.ShowImageMargin = false;
			settingsMenu.Items.Add("Settings…",null,delegate { Settings(); });
			settingsMenu.Items.Add(new ToolStripSeparator());
			settingsMenu.Items.Add("Import presets…",null,delegate { ImportPresets(); });
			settingsMenu.Items.Add("Export presets…",null,delegate { ExportPresets(); });
			ToolStripMenuItem rivaTunerMenu=new ToolStripMenuItem("RivaTuner");
			rivaTunerMenu.DropDownItems.Add("Import from installed registry…",null,delegate { ImportRivaTuner(false); });
			rivaTunerMenu.DropDownItems.Add("Import from registry backup…",null,delegate { ImportRivaTuner(true); });
			settingsMenu.Items.Add(rivaTunerMenu);
			settingsMenu.Items.Add(new ToolStripSeparator());
			settingsMenu.Items.Add("Open configuration folder",null,delegate { OpenFolder(); });
			settingsMenu.Items.Add("Open log folder",null,delegate { OpenLogFolder(); });
			settingsMenu.Items.Add("Export diagnostic log…",null,delegate { ExportLog(); });
			settingsMenu.Items.Add(new ToolStripSeparator());
			settingsMenu.Items.Add("About",null,delegate { About(); });
			ThemedButton gearButton = Theme.Button("\u2699",46,null);
			gearButton.Font = new Font("Segoe UI Symbol",17);
			gearButton.GearIcon=true;
			gearButton.AccessibleName = "Settings and tools";
			gearButton.AccessibleDescription = "Opens the settings and tools menu";
			gearButton.Anchor = AnchorStyles.Right;
			gearButton.Click += delegate
			{
				settingsMenu.Show(gearButton,new Point(gearButton.ClientSize.Width,0),ToolStripDropDownDirection.AboveLeft);
			};
			tips.SetToolTip(gearButton,"Settings and tools");

			TableLayoutPanel body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
			body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,42)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,58));
			SurfaceCard presetCard = new SurfaceCard { Dock = DockStyle.Fill, Padding = new Padding(12), Margin = new Padding(0,0,6,0) };
			TableLayoutPanel rightStack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(6,0,0,0) };
			rightStack.RowStyles.Add(new RowStyle(SizeType.Percent,100));
			rightStack.RowStyles.Add(new RowStyle(SizeType.Absolute,12));
			rightStack.RowStyles.Add(new RowStyle(SizeType.Absolute,164));
			SurfaceCard settingsCard = new SurfaceCard { Dock = DockStyle.Fill, Padding = new Padding(14,12,14,12), Margin = Padding.Empty };
			SurfaceCard hotkeysCard = new SurfaceCard { Dock = DockStyle.Fill, Padding = new Padding(14,10,14,10), Margin = Padding.Empty };
			TableLayoutPanel left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
			left.RowStyles.Add(new RowStyle(SizeType.Absolute,43)); left.RowStyles.Add(new RowStyle(SizeType.Percent,100)); left.RowStyles.Add(new RowStyle(SizeType.Absolute,43));
			TableLayoutPanel presetListHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
			presetListHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
			presetListHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,46));
			presetListHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,46));
			presetListHeader.Controls.Add(new Label { Text = "Presets", Font = new Font("Segoe UI",13,FontStyle.Bold), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft },0,0);
			up = Theme.Button("\u25B2",40,delegate { MovePreset(-1); }); up.TriangleDirection=-1;
			down = Theme.Button("\u25BC",40,delegate { MovePreset(1); }); down.TriangleDirection=1;
			up.Font = new Font("Segoe UI Symbol",12); down.Font = new Font("Segoe UI Symbol",12);
			up.AccessibleName = "Move preset up"; down.AccessibleName = "Move preset down";
			up.Anchor = AnchorStyles.Right; down.Anchor = AnchorStyles.Right;
			tips.SetToolTip(up,"Move preset up"); tips.SetToolTip(down,"Move preset down");
			presetListHeader.Controls.Add(up,1,0); presetListHeader.Controls.Add(down,2,0);
			left.Controls.Add(presetListHeader,0,0);
			list.DrawItem += DrawPreset; list.SelectedIndexChanged += delegate { if (!suppress && ready) { CancelPreview("Preview reverted."); ShowSelection(); } };
			list.DoubleClick += delegate { ApplySelected(); };
			list.MouseMove+=ShowPresetTooltip;
			list.MouseLeave+=delegate { ClearPresetTooltip(); };
			list.MouseWheel+=delegate { ClearPresetTooltip(); };
			list.Resize+=delegate { ClearPresetTooltip(); };
			left.Controls.Add(list,0,1);
			TableLayoutPanel first = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=7, RowCount=1, Margin=new Padding(list.Margin.Left,0,list.Margin.Right,0) };
			first.RowStyles.Add(new RowStyle(SizeType.Percent,100));
			for(int column=0;column<7;column++)
				first.ColumnStyles.Add(column%2==0?new ColumnStyle(SizeType.Percent,25):new ColumnStyle(SizeType.Absolute,6));
			ThemedButton newPreset = Theme.Button("New",70,delegate { CreatePreset(false); });
			duplicate = Theme.Button("Duplicate",90,delegate { CreatePreset(true); });
			rename = Theme.Button("Rename",85,delegate { RenamePreset(); });
			delete = Theme.Button("Delete",70,delegate { DeletePreset(); });
			ThemedButton[] presetActions={newPreset,duplicate,rename,delete};
			for(int index=0;index<presetActions.Length;index++)
			{
				presetActions[index].Dock=DockStyle.Fill;
				presetActions[index].Margin=new Padding(0,4,0,4);
				first.Controls.Add(presetActions[index],index*2,0);
			}
			left.Controls.Add(first,0,2);
			presetCard.Controls.Add(left); body.Controls.Add(presetCard,0,0);

			TableLayoutPanel right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Margin = Padding.Empty };
			foreach (int height in new[] {43,25,37,67,67,67,29,43}) right.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
			TableLayoutPanel presetHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
			presetHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
			presetHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			heading.Dock = DockStyle.Fill; heading.Font = new Font("Segoe UI",16,FontStyle.Bold); heading.TextAlign = ContentAlignment.MiddleLeft; heading.AutoEllipsis = true;
			apply = Theme.Button("Apply preset",155,delegate { ApplySelected(); });
			apply.Anchor = AnchorStyles.Right;
			presetHeader.Controls.Add(heading,0,0); presetHeader.Controls.Add(apply,1,0); right.Controls.Add(presetHeader,0,0);
			targetLabel.Dock = DockStyle.Fill; targetLabel.Text = "Target display"; right.Controls.Add(targetLabel,0,1);
			display.SelectedIndexChanged += delegate { if (!suppress && ready) ChangeTarget(); }; right.Controls.Add(display,0,2);

			// A separate hotkeys tile follows the preset workflow. The switch
			// displays persisted state; a click uses the same ToggleHotkeys path
			// as the tray menu and registered global toggle shortcut.
			TableLayoutPanel keyRows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
			keyRows.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
			keyRows.RowStyles.Add(new RowStyle(SizeType.Percent,100));
			TableLayoutPanel assignmentRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
			assignmentRow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
			assignmentRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,126));
			assignmentRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
			assign = Theme.Button("Hotkeys",120,delegate { EditHotkeys(); });
			assign.Anchor = AnchorStyles.Left;
			assign.AccessibleName = "Assign hotkeys";
			assign.AccessibleDescription = "Edit the selected preset and global enable/disable shortcuts";
			tips.SetToolTip(assign,"Assign the selected preset hotkey or the global enable/disable hotkey");
			keyLabel.Dock = DockStyle.Fill; keyLabel.Tag = "muted"; keyLabel.TextAlign = ContentAlignment.MiddleLeft; keyLabel.AutoEllipsis = true;
			assignmentRow.Controls.Add(assign,0,0); assignmentRow.Controls.Add(keyLabel,1,0); keyRows.Controls.Add(assignmentRow,0,0);

			TableLayoutPanel switchRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = new Padding(0,6,0,0) };
			switchRow.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
			switchRow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
			switchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,158));
			switchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,106));
			switchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
			switchRow.Controls.Add(new Label { Text="All preset hotkeys", Font=new Font("Segoe UI",10,FontStyle.Bold), Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft },0,0);
			toggle = new ThemedSwitch { Anchor = AnchorStyles.Left };
			toggle.AccessibleName="All preset hotkeys";
			toggle.Click += delegate { ToggleHotkeys(); };
			switchRow.Controls.Add(toggle,1,0);
			toggleKeyLabel.Dock = DockStyle.Fill; toggleKeyLabel.Tag = "muted"; toggleKeyLabel.TextAlign = ContentAlignment.MiddleLeft; toggleKeyLabel.AutoEllipsis = true;
			switchRow.Controls.Add(toggleKeyLabel,0,1);switchRow.SetColumnSpan(toggleKeyLabel,3);
			keyRows.Controls.Add(switchRow,0,1);
			hotkeysCard.Controls.Add(keyRows);
			right.Controls.Add(Slider("Brightness",brightness,brightnessLabel,-SliderScale.BrightnessLimit,SliderScale.BrightnessLimit,0,SliderScale.StandardBrightnessStep),0,3);
			right.Controls.Add(Slider("Contrast",contrast,contrastLabel,-Adjustment.ContrastLimit,Adjustment.ContrastLimit,0,5),0,4);
			right.Controls.Add(Slider("Gamma",gamma,gammaLabel,Adjustment.GammaMinimum,Adjustment.GammaMaximum,100,5),0,5);
			previewLabel.Dock = DockStyle.Fill; previewLabel.Tag = "muted"; right.Controls.Add(previewLabel,0,6);
			FlowLayoutPanel actions = Theme.Flow();
			keep = Theme.Button("Keep & save",126,delegate { KeepPreview(); }); revert = Theme.Button("Revert",90,delegate { CancelPreview("Preview reverted."); });
			actions.Controls.AddRange(new Control[]{keep,revert}); right.Controls.Add(actions,0,7);
			settingsCard.Controls.Add(right); rightStack.Controls.Add(settingsCard,0,0); rightStack.Controls.Add(hotkeysCard,0,2);
			body.Controls.Add(rightStack,1,0); root.Controls.Add(body,0,0);

			// Status and application-wide controls share one footer, outside the cards.
			TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(4,8,0,0) };
			footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
			footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,286));
			TableLayoutPanel messages = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0,0,8,0) };
			messages.RowStyles.Add(new RowStyle(SizeType.Absolute,27)); messages.RowStyles.Add(new RowStyle(SizeType.Percent,100));
			state.Dock = DockStyle.Fill; state.AutoEllipsis = true; state.Font = new Font("Segoe UI",10,FontStyle.Bold); messages.Controls.Add(state,0,0);
			status.Dock = DockStyle.Fill; status.AutoEllipsis = true; messages.Controls.Add(status,0,1);
			state.TextChanged += delegate { tips.SetToolTip(state,state.Text); };
			status.TextChanged += delegate { tips.SetToolTip(status,status.Text); };
			footer.Controls.Add(messages,0,0);
			FlowLayoutPanel windowActions = Theme.Flow(); windowActions.FlowDirection = FlowDirection.RightToLeft;
			windowActions.Dock = DockStyle.None; windowActions.Anchor = AnchorStyles.Top | AnchorStyles.Right;
			windowActions.Size = new Size(286,42); windowActions.Margin = new Padding(0,4,0,0);
			windowActions.Controls.Add(gearButton);
			windowActions.Controls.Add(Theme.Button("Exit",70,delegate { ExitApp(); }));
			windowActions.Controls.Add(Theme.Button("Minimize to tray",145,delegate { HideToTray(); }));
			footer.Controls.Add(windowActions,1,0); root.Controls.Add(footer,0,1);
			Theme.AttachLayout(this,root,new Size(980,692));
			tips.SetToolTip(brightness,"Relative brightness offset; does not change the monitor backlight.");
			tips.SetToolTip(contrast,"Relative tonal contrast, applied to the original display ramp.");
			tips.SetToolTip(gamma,"Gamma greater than 1.00 brightens intermediate tones.");
			tips.SetToolTip(keep,"Confirm the displayed preview and save these values to the selected preset.");
			tips.SetToolTip(display,"Presets can follow the primary display or target a specific monitor interface.");
			tips.SetToolTip(toggle,"Release preset hotkeys without closing the application. The optional toggle shortcut stays registered.");
			tray.Icon = icon; tray.ContextMenuStrip = trayMenu;
			tray.DoubleClick += delegate { ShowFromTray(); };
			trayMenu.Opening += delegate(object sender,System.ComponentModel.CancelEventArgs arguments)
			{
				// Opening an empty WinForms context menu can default to cancellation.
				// Normally the menu is already populated before we get here.
				if(trayMenuDirty || trayMenu.Items.Count==0)BuildTrayMenu();
				arguments.Cancel=trayMenu.Items.Count==0;
			};
			trayMenu.Closed += delegate { if(trayMenuDirty)QueueTrayMenuRefresh(); };
			timer.Tick += delegate { Tick(); };
			Resize += delegate { if (ready && WindowState == FormWindowState.Minimized) HideToTray(); };
			Shown += delegate { InitializeSessionUi(); };
			string initialStatus=recoveredAtStartup?"Original display settings recovered. Ready to use.":"Original is protected. Create a preset or assign an Original hotkey.";
			status.Text=string.IsNullOrEmpty(session.StartupWarning)?initialStatus:session.StartupWarning+" "+initialStatus;
			RefreshList("original"); ApplyTheme();
			// Populate from the loaded configuration before exposing the tray icon.
			BuildTrayMenu(); tray.Visible=true;
		}
		// Hidden startup uses a message-loop context with no visible MainForm.
		// A real HWND is needed for hotkeys even while this window is hidden.
		internal void InitializeForTray()
		{
			if(!IsHandleCreated)CreateHandle();
			InitializeSessionUi();
		}
		private void InitializeSessionUi()
		{
			if(ready)return;
			ready=true; ApplyTheme(); RegisterAtStartup(); RefreshList("original");
		}
		private string SelectedId() { Row row = list.SelectedItem as Row; return row == null ? "original" : row.Id; }
		private Preset FindPreset(string id) { return config.Presets.Find(delegate(Preset preset) { return preset.Id == id; }); }
		private static Preset FindPreset(Configuration value, string id) { return value.Presets.Find(delegate(Preset preset) { return preset.Id == id; }); }
		private KeyAssignment KeyFor(string id)
		{
			if (id == "original") return config.OriginalHotkey;
			if (id == "toggle") return config.ToggleHotkey;
			Preset preset = FindPreset(id); return preset == null ? new KeyAssignment() : preset.Hotkey;
		}
		private static void SetKey(Configuration value, string id, KeyAssignment key)
		{
			if (id == "original") value.OriginalHotkey = key;
			else if (id == "toggle") value.ToggleHotkey = key;
			else FindPreset(value,id).Hotkey = key;
		}

		private void RefreshList(string selected)
		{
			ClearPresetTooltip();
			suppress = true;
			try
			{
				list.BeginUpdate(); list.Items.Clear();
				list.Items.Add(new Row { Id = "original", Name = "Original" });
				foreach (Preset preset in config.Presets) list.Items.Add(new Row { Id = preset.Id, Name = preset.Name });
				list.SelectedIndex = 0;
				for (int index=0;index<list.Items.Count;index++) if (((Row)list.Items[index]).Id == selected) { list.SelectedIndex=index; break; }
				list.EndUpdate();
			}
			finally { suppress = false; }
			ShowSelection();
		}
		private void ClearPresetTooltip()
		{
			if(hoveredPresetIndex==-1)return;
			hoveredPresetIndex=-1; tips.SetToolTip(list,null);
		}
		private void ShowPresetTooltip(object sender,MouseEventArgs arguments)
		{
			int index=list.IndexFromPoint(arguments.Location);
			if(index==ListBox.NoMatches || !list.GetItemRectangle(index).Contains(arguments.Location)){ClearPresetTooltip();return;}
			if(index==hoveredPresetIndex)return;
			hoveredPresetIndex=index;
			Row row=(Row)list.Items[index];
			string first,second;
			PresetRowText(row,out first,out second);
			using(Graphics graphics=list.CreateGraphics())
			using(Font bold=new Font(list.Font,FontStyle.Bold))
			{
				Rectangle bounds=list.GetItemRectangle(index);
				int available=Math.Max(1,bounds.Width-(int)Math.Round(26f*graphics.DpiX/96f));
				TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
				bool clipped=TextRenderer.MeasureText(graphics,first,bold,new Size(int.MaxValue,int.MaxValue),flags).Width>available ||
					TextRenderer.MeasureText(graphics,second,list.Font,new Size(int.MaxValue,int.MaxValue),flags).Width>available;
				tips.SetToolTip(list,clipped?first+"\r\n"+second:null);
			}
		}
		private void PresetRowText(Row row,out string first,out string second)
		{
			Preset preset=FindPreset(row.Id);
			first=row.Name+(row.Id=="original"?" (protected)":session.IsActive(row.Id)?" • Last applied":"");
			second=(preset==null?"All displays":preset.DisplayLabel)+"  |  "+KeyFor(row.Id);
		}
		private void DrawPreset(object sender, DrawItemEventArgs arguments)
		{
			if (arguments.Index < 0 || arguments.Index >= list.Items.Count) return;
			Row row = (Row)list.Items[arguments.Index];
			bool selected = (arguments.State & DrawItemState.Selected)!=0;
			bool highContrast = SystemInformation.HighContrast;
			float scale = arguments.Graphics.DpiX/96f;
			Func<int,int> pixels = delegate(int logical) { return Math.Max(1,(int)Math.Round(logical*scale)); };
			Color back = selected ? ThemePalette.Selection(dark) : list.BackColor;
			Color fore = selected && highContrast ? SystemColors.HighlightText : list.ForeColor;
			Color secondary = highContrast ? fore : ThemePalette.Muted(dark);
			Rectangle itemBounds = arguments.Bounds;
			Rectangle rowBounds = Rectangle.Inflate(itemBounds,-pixels(1),-pixels(3));
			using (SolidBrush brush = new SolidBrush(list.BackColor)) arguments.Graphics.FillRectangle(brush,itemBounds);
			if (selected && rowBounds.Width>2 && rowBounds.Height>2)
			{
				if (highContrast)
				{
					using (SolidBrush brush = new SolidBrush(back)) arguments.Graphics.FillRectangle(brush,rowBounds);
				}
				else
				{
					SmoothingMode previous = arguments.Graphics.SmoothingMode;
					arguments.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
					using (GraphicsPath path = RoundedSurface.PathFor(rowBounds,pixels(7)))
					using (SolidBrush brush = new SolidBrush(back)) arguments.Graphics.FillPath(brush,path);
					Rectangle accent = new Rectangle(rowBounds.X+pixels(3),rowBounds.Y+pixels(12),pixels(3),Math.Max(1,rowBounds.Height-pixels(24)));
					using (GraphicsPath path = RoundedSurface.PathFor(accent,pixels(2)))
					using (SolidBrush brush = new SolidBrush(ThemePalette.Accent(dark))) arguments.Graphics.FillPath(brush,path);
					arguments.Graphics.SmoothingMode = previous;
				}
			}
			else if (!selected && !highContrast)
			{
				using (Pen divider = new Pen(ThemePalette.Border(dark)))
					arguments.Graphics.DrawLine(divider,itemBounds.Left+pixels(12),itemBounds.Bottom-1,itemBounds.Right-pixels(12),itemBounds.Bottom-1);
			}
			string first,second;
			PresetRowText(row,out first,out second);
			Rectangle firstRect = new Rectangle(itemBounds.X+pixels(14),itemBounds.Y+pixels(8),Math.Max(1,itemBounds.Width-pixels(26)),pixels(25));
			Rectangle secondRect = new Rectangle(itemBounds.X+pixels(14),itemBounds.Y+pixels(32),Math.Max(1,itemBounds.Width-pixels(26)),pixels(23));
			using (Font bold = new Font(list.Font,FontStyle.Bold))
				TextRenderer.DrawText(arguments.Graphics,first,bold,firstRect,fore,TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
			TextRenderer.DrawText(arguments.Graphics,second,list.Font,secondRect,secondary,TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
			if ((arguments.State & DrawItemState.Focus)!=0 && list.Focused && rowBounds.Width>6 && rowBounds.Height>6)
				ControlPaint.DrawFocusRectangle(arguments.Graphics,Rectangle.Inflate(rowBounds,-pixels(3),-pixels(3)),fore,back);
		}

		private void ShowSelection()
		{
			suppress = true;
			try
			{
				Preset preset = FindPreset(SelectedId()); bool custom = preset != null;
				heading.Text = custom ? preset.Name : "Original";
				tips.SetToolTip(heading,heading.Text);
				display.Items.Clear();
				if (!custom)
				{
					display.Items.Add(new DisplayChoice { Id = "original", Label = "All captured displays — startup settings" }); display.SelectedIndex = 0;
					SetSliders(new Adjustment(0,0,100));
				}
				else
				{
					display.Items.Add(new DisplayChoice { Id = "primary", Label = "Follow primary display" });
					foreach (Native.Target target in session.Connected()) display.Items.Add(new DisplayChoice { Id = target.Identity, Label = target.ToString() });
					bool found = false;
					for (int index=0;index<display.Items.Count;index++) if (((DisplayChoice)display.Items[index]).Id == preset.DisplayId) { display.SelectedIndex=index; found=true; break; }
					if (!found) { display.Items.Add(new DisplayChoice { Id=preset.DisplayId, Label=preset.DisplayLabel + " (unavailable)" }); display.SelectedIndex=display.Items.Count-1; }
					SetSliders(preset.Values);
				}
				display.Enabled = custom; brightness.Enabled = contrast.Enabled = gamma.Enabled = custom;
				duplicate.Enabled = rename.Enabled = delete.Enabled = custom;
				up.Enabled = custom && config.Presets.IndexOf(preset)>0;
				down.Enabled = custom && config.Presets.IndexOf(preset)<config.Presets.Count-1;
				apply.Text = custom ? "Apply preset" : "Restore Original";
				keyLabel.Text = "Hotkey: " + KeyFor(SelectedId());
				previewLabel.Text = custom ? "Adjust sliders for live preview." : "Original cannot be edited or deleted.";
			}
			finally { suppress = false; }
			RefreshStatus();
		}

		private Control Slider(string name, TrackBar slider, Label value, int lower, int upper, int initial, int tick)
		{
			TableLayoutPanel panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0,2,0,2) };
			panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,72)); panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,28));
			panel.RowStyles.Add(new RowStyle(SizeType.Absolute,25)); panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
			panel.Controls.Add(new Label { Text=name, Dock=DockStyle.Fill },0,0); value.Dock=DockStyle.Fill; value.Font=new Font("Segoe UI",10,FontStyle.Bold); value.TextAlign=ContentAlignment.TopRight; panel.Controls.Add(value,1,0);
			slider.AccessibleName=name; slider.Minimum=lower; slider.Maximum=upper; slider.Value=initial; slider.TickFrequency=tick; slider.TickStyle=TickStyle.None; slider.Dock=DockStyle.Fill;
			slider.ValueChanged += delegate { SliderChanged(); }; panel.Controls.Add(slider,0,1); panel.SetColumnSpan(slider,2); return panel;
		}
		private Adjustment ReadSliders() { return new Adjustment(SliderScale.BrightnessValue(brightness.Value,rivaTunerSliders),contrast.Value,gamma.Value,rivaTunerSliders); }
		private static void SetLabelText(Label label,string text)
		{
			if(label.Text!=text) label.Text=text;
		}
		private void LabelSliders()
		{
			SetLabelText(brightnessLabel,Adjustment.BrightnessText(SliderScale.BrightnessValue(brightness.Value,rivaTunerSliders),rivaTunerSliders,CultureInfo.CurrentCulture));
			SetLabelText(contrastLabel,contrast.Value.ToString("+0;-0;0")+"%");
			SetLabelText(gammaLabel,(gamma.Value/100.0).ToString("F2"));
		}
		private void SetSliders(Adjustment adjustment)
		{
			bool old=suppress; suppress=true;
			try
			{
				rivaTunerSliders=adjustment.RivaTunerCurve;
				// The range never changes when selecting a different preset.
				// Keyboard movement still advances one unit of the stored value.
				brightness.SmallChange=SliderScale.BrightnessStep(rivaTunerSliders);
				brightness.LargeChange=5*brightness.SmallChange;
				brightness.Value=SliderScale.BrightnessPosition(adjustment.Brightness,rivaTunerSliders);
				contrast.Value=adjustment.Contrast; gamma.Value=adjustment.GammaPercent; LabelSliders();
			}
			finally { suppress=old; }
		}

		private void SliderChanged()
		{
			if (suppress || !ready || editing) { LabelSliders(); return; }
			// Snap the visual brightness position to the exact stored unit.
			// The nested ValueChanged is suppressed, so only one preview starts.
			int snapped=SliderScale.BrightnessPosition(SliderScale.BrightnessValue(brightness.Value,rivaTunerSliders),rivaTunerSliders);
			if(brightness.Value!=snapped)
			{
				suppress=true;
				try { brightness.Value=snapped; }
				finally { suppress=false; }
			}
			LabelSliders();
			Preset preset=FindPreset(SelectedId()); if (preset==null) return;
			if(preview==null)
			{
				Adjustment current=ReadSliders(), saved=preset.Values;
				if(current.Brightness==saved.Brightness && current.Contrast==saved.Contrast && current.GammaPercent==saved.GammaPercent)return;
			}
			try
			{
				if (preview==null) { preview=session.BeginPreview(preset.DisplayId); previewPresetId=preset.Id; }
				pending=true; nextApply=clock.ElapsedMilliseconds+100; deadline=clock.ElapsedMilliseconds+15000; timer.Start();
			}
			catch (Exception error) { Report("Preview could not start.",error); SetSliders(preset.Values); RefreshStatus(); return; }
			RefreshPreviewControls();
		}
		private void Tick()
		{
			if (displayChanged && !editing)
			{
				displayChanged=false;
				bool restored = preview == null || CancelPreview("Display configuration changed. Preview cancelled.");
				ShowSelection();
				if (restored) status.Text="Display configuration changed. Presets were not automatically reapplied. Restart to capture newly connected displays.";
			}
			if (preview==null) { if (!displayChanged) timer.Stop(); return; }
			long now=clock.ElapsedMilliseconds;
			if (now>=deadline) { CancelPreview("Preview expired. Previous display settings restored."); return; }
			if (pending && now>=nextApply)
			{
				try { session.PreviewValues(preview,ReadSliders()); pending=false; }
				catch (Exception error)
				{
					preview=null; pending=false; Report("Preview failed.",error); ShowSelection(); return;
				}
			}
			RefreshPreviewControls();
		}
		private bool CancelPreview(string reason)
		{
			if (preview==null) return true;
			DisplaySession.Preview previous=preview; preview=null; pending=false;
			try { session.Revert(previous); status.Text=reason; }
			catch (Exception error) { Report("Preview restoration failed.",error); ShowSelection(); return false; }
			ShowSelection(); return true;
		}
		private void KeepPreview()
		{
			if (preview==null || pending || previewPresetId!=SelectedId()) return;
			DisplaySession.Preview previous=preview; preview=null; pending=false;
			Configuration candidate=Storage.Clone(config); Preset preset=FindPreset(candidate,previewPresetId); Adjustment adjustment=ReadSliders();
			preset.Brightness=adjustment.Brightness; preset.Contrast=adjustment.Contrast; preset.GammaPercent=adjustment.GammaPercent; preset.RivaTunerCurve=adjustment.RivaTunerCurve;
			if(adjustment.RequiresExtendedFormat)candidate.Version=Math.Max(candidate.Version,3);
			if(preset.AutoName) preset.Name=UniqueName(candidate,Preset.SuggestedName(adjustment,CultureInfo.CurrentCulture),preset.Id);
			try
			{
				session.ConfirmPreview(previous,preset);
				if (!Commit(candidate,true)) { session.Revert(previous); ShowSelection(); return; }
				status.Text="Preset saved: "+preset.Name; Storage.Log(status.Text+" | "+preset.Values);
			}
			catch (Exception error)
			{
				Report("Could not keep the preview.",error);
				try { session.RestoreAll(false); } catch (Exception recovery) { Report("Recovery incomplete.",recovery); }
			}
			RefreshList(preset.Id);
		}
		private void ApplySelected() { ApplyAction(SelectedId()); }
		private void ApplyAction(string id)
		{
			if (!CancelPreview("Preview cancelled." ) && id!="original") return;
			try
			{
				if (id=="original") { session.RestoreAll(true); status.Text="Original settings restored."; Storage.Log(status.Text); }
				else
				{
					Preset preset=FindPreset(id); if (preset==null) return;
					session.Apply(preset); status.Text="Applied: "+preset.Name;
				}
			}
			catch (Exception error) { Report("Preset could not be applied.",error); }
			RefreshStatus();
		}

		private void Report(string friendly, Exception error)
		{
			status.Text=friendly+" "+error.Message; Storage.Log(friendly+"\r\nTechnical detail: "+error,LogLevel.Error);
		}
		// During a preview only these controls change. Do not refresh the preset
		// list, tray, hotkey labels or their tooltips on every slider/timer event.
		private void RefreshPreviewControls()
		{
			bool canKeep=preview!=null&&!pending, canRevert=preview!=null;
			if(keep.Enabled!=canKeep) keep.Enabled=canKeep;
			if(revert.Enabled!=canRevert) revert.Enabled=canRevert;
			apply.Primary=preview==null; keep.Primary=preview!=null;
			if(preview!=null)
				SetLabelText(previewLabel,pending ? "Applying preview..." :
					"Keep or revert preview (" + Math.Max(1,(deadline-clock.ElapsedMilliseconds+999)/1000) + "s)");
		}
		private void RefreshStatus()
		{
			SetLabelText(state,"Last applied: "+session.Status());
			RefreshPreviewControls();
			toggle.Checked=config.HotkeysEnabled;
			toggle.Text=config.HotkeysEnabled ? "On" : "Off";
			SetLabelText(toggleKeyLabel,"Toggle hotkey: "+KeyFor("toggle"));
			tips.SetToolTip(toggleKeyLabel,"Enable or disable preset hotkeys: "+KeyFor("toggle"));
			tips.SetToolTip(keyLabel, registrationWarning.Length > 0 ? registrationWarning : "Selected preset hotkey: "+KeyFor(SelectedId()));
			string tooltip="DPM | "+(config.HotkeysEnabled?"Hotkeys on":"Hotkeys off")+" | "+session.Status();
			if (registrationWarning.Length>0) tooltip="DPM | Hotkey conflict | "+session.Status();
			tray.Text=tooltip.Length>63?tooltip.Substring(0,63):tooltip;
			ClearPresetTooltip(); list.Invalidate();
		}

		private void RegisterAtStartup()
		{
			List<string> errors=hotkeys.Register(config,false);
			registrationWarning=string.Join("; ",errors.ToArray());
			if (errors.Count>0) { status.Text=(string.IsNullOrEmpty(session.StartupWarning)?"":session.StartupWarning+" ")+"Some hotkeys are unavailable: "+registrationWarning; Storage.Log(status.Text,LogLevel.Warning); }
		}
		private bool Commit(Configuration candidate,bool strictHotkeys)
		{
			Configuration previous=config;
			bool change=HotkeyManager.Fingerprint(previous)!=HotkeyManager.Fingerprint(candidate);
			try
			{
				Storage.Validate(candidate);
				if (change)
				{
					string failure=hotkeys.ReleaseAll(); if (failure.Length>0) throw new InvalidOperationException("Could not release previous hotkeys: "+failure);
					List<string> errors=hotkeys.Register(candidate,strictHotkeys);
					if (strictHotkeys && errors.Count>0) throw new InvalidOperationException(string.Join("\r\n",errors.ToArray()));
					registrationWarning=string.Join("; ",errors.ToArray());
				}
				Storage.Save(candidate); config=candidate;
				if (change&&registrationWarning.Length>0) status.Text="Some hotkeys are unavailable: "+registrationWarning;
			}
			catch (Exception error)
			{
				if (change) { hotkeys.ReleaseAll(); List<string> errors=hotkeys.Register(previous,false); registrationWarning=string.Join("; ",errors.ToArray()); }
				Report("Settings were not saved; previous configuration retained.",error);
				if (registrationWarning.Length>0) status.Text+=" Hotkey recovery: "+registrationWarning;
				return false;
			}
			if(TrayMenuNeedsRefresh(previous,candidate))QueueTrayMenuRefresh();
			return true;
		}

		private void ToggleHotkeys()
		{
			Configuration candidate=Storage.Clone(config); candidate.HotkeysEnabled=!candidate.HotkeysEnabled;
			if (Commit(candidate,false) && registrationWarning.Length==0) { status.Text=config.HotkeysEnabled?"Preset hotkeys enabled.":"Preset hotkeys released. Buttons and tray actions remain available."; Storage.Log(status.Text); }
			RefreshStatus();
		}

		private DialogResult ShowModal(Form dialog)
		{
			return WithSuspendedHotkeys(delegate { Theme.PrepareDialog(dialog,dark,appIcon); return dialog.ShowDialog(this); });
		}
		private DialogResult WithSuspendedHotkeys(Func<DialogResult> show)
		{
			if (!CancelPreview("Preview cancelled before opening the dialog.")) return DialogResult.Cancel;
			editing=true; string release=hotkeys.ReleaseAll();
			if (release.Length>0)
			{
				editing=false;
				Report("Could not suspend hotkeys. Exit and restart before making further changes.",new InvalidOperationException(release));
				return DialogResult.Cancel;
			}
			try { return show(); }
			finally { editing=false; RegisterAtStartup(); RefreshStatus(); }
		}
		private void EditHotkeys()
		{
			if (hotkeys.Faulted) { status.Text="Restart to change hotkeys. A previous shortcut could not be released."; return; }
			string id=SelectedId();
			string title=id=="original"?"Original":FindPreset(id).Name;
			using (HotkeyEditor dialog=new HotkeyEditor(title,id,KeyFor(id),KeyFor("toggle"),HotkeyManager.Bindings(config)))
			{
				if (ShowModal(dialog)!=DialogResult.OK) return;
				// Save and register both assignments atomically through the existing
				// validation/rollback path. Cancel or a conflict changes neither.
				Configuration candidate=Storage.Clone(config);
				SetKey(candidate,id,dialog.PresetResult);
				SetKey(candidate,"toggle",dialog.ToggleResult);
				if (Commit(candidate,true)) status.Text="Hotkey assignments saved.";
			}
			RefreshList(SelectedId());
		}

		internal static string UniqueName(Configuration configuration,string proposed,string exceptId=null)
		{
			string baseName=proposed.Length>54?proposed.Substring(0,54):proposed;
			string result=baseName; int index=2;
			while (!Storage.ValidName(result)||configuration.Presets.Any(delegate(Preset preset){return preset.Id!=exceptId&&preset.Name.Equals(result,StringComparison.OrdinalIgnoreCase);})) result=baseName+" ("+(index++)+")";
			return result;
		}
		internal static string PresetNameProblem(Configuration configuration,string name,string exceptId)
		{
			if(string.IsNullOrWhiteSpace(name))return "Enter a preset name.";
			if(name.Equals("Original",StringComparison.OrdinalIgnoreCase))return "Original is protected. Choose a different name.";
			if(!Storage.ValidName(name))return "Choose a valid name of up to 64 characters.";
			if(configuration.Presets.Any(delegate(Preset preset){return preset.Id!=exceptId&&preset.Name.Equals(name,StringComparison.OrdinalIgnoreCase);}))
				return "A preset with this name already exists. Choose a different name.";
			return null;
		}
		private string PromptName(string title,string initial,string exceptId)
		{
			using (InputDialog dialog=new InputDialog(title,initial,delegate(string name){return PresetNameProblem(config,name,exceptId);}))
			{
				if (ShowModal(dialog)!=DialogResult.OK) return null;
				string name=dialog.Value;
				return PresetNameProblem(config,name,exceptId)==null?name:null;
			}
		}
		private void CreatePreset(bool copy)
		{
			Preset source=FindPreset(SelectedId()); if (copy&&source==null) return;
			if (config.Presets.Count>=100) { status.Text="A maximum of 100 presets is supported."; return; }
			Adjustment values=copy?source.Values:new Adjustment(0,0,100);
			bool useAutoName=!copy||source.AutoName;
			string suggested=UniqueName(config,useAutoName?Preset.SuggestedName(values,CultureInfo.CurrentCulture):source.Name+" copy");
			string name=PromptName(copy?"Duplicate preset":"New preset",suggested,null); if (name==null) return;
			Preset preset=new Preset{Id=Guid.NewGuid().ToString("N"),Name=name,AutoName=useAutoName&&name==suggested,DisplayId=copy?source.DisplayId:"primary",DisplayLabel=copy?source.DisplayLabel:"Primary display",Brightness=values.Brightness,Contrast=values.Contrast,GammaPercent=values.GammaPercent,RivaTunerCurve=values.RivaTunerCurve,Hotkey=new KeyAssignment()};
			Configuration candidate=Storage.Clone(config); candidate.Presets.Add(preset);
			if (Commit(candidate,true)) { status.Text="Preset created. Adjust the sliders and keep a preview."; RefreshList(preset.Id); }
		}
		private void RenamePreset()
		{
			Preset preset=FindPreset(SelectedId()); if(preset==null)return;
			string name=PromptName("Rename preset",preset.Name,preset.Id); if(name==null)return;
			Configuration candidate=Storage.Clone(config); Preset renamed=FindPreset(candidate,preset.Id);
			renamed.Name=name; renamed.AutoName=false;
			if(Commit(candidate,true)){session.RenameActive(preset.Id,name); status.Text="Preset renamed."; RefreshList(preset.Id);}
		}
		private void DeletePreset()
		{
			Preset preset=FindPreset(SelectedId()); if(preset==null)return;
			if (!CancelPreview("Preview cancelled.")) return;
			if(MessageDialog.Show(this,"Delete preset ‘"+preset.Name+"’?\r\n\r\nOriginal is unaffected. Export presets first if you want to keep a copy.",titleText,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
			try { session.RestorePreset(preset.Id); }
			catch(Exception error){Report("Could not safely remove the active preset.",error);return;}
			Configuration candidate=Storage.Clone(config); candidate.Presets.RemoveAll(delegate(Preset item){return item.Id==preset.Id;});
			if(Commit(candidate,true)){status.Text="Preset deleted.";RefreshList("original");}
		}
		private void MovePreset(int direction)
		{
			CancelPreview("Preview cancelled.");
			string id=SelectedId(); Configuration candidate=Storage.Clone(config); Preset preset=FindPreset(candidate,id); if(preset==null)return;
			int index=candidate.Presets.IndexOf(preset),next=index+direction; if(next<0||next>=candidate.Presets.Count)return;
			candidate.Presets.RemoveAt(index);candidate.Presets.Insert(next,preset);
			if(Commit(candidate,true))RefreshList(id);
		}
		private void ChangeTarget()
		{
			Preset preset=FindPreset(SelectedId()); DisplayChoice choice=display.SelectedItem as DisplayChoice;
			if(preset==null||choice==null||choice.Id==preset.DisplayId)return;
			if (!CancelPreview("Preview cancelled.")) return;
			try { session.RestorePreset(preset.Id); }
			catch(Exception error){Report("Could not safely change the target display.",error);ShowSelection();return;}
			Configuration candidate=Storage.Clone(config); Preset changed=FindPreset(candidate,preset.Id); changed.DisplayId=choice.Id; changed.DisplayLabel=choice.Id=="primary"?"Primary display":choice.Label;
			if(Commit(candidate,true))status.Text="Target saved. Select Apply to use it.";
			RefreshList(preset.Id);
		}

		private void ImportPresets()
		{
			CancelPreview("Preview cancelled.");
			using(OpenFileDialog dialog=new OpenFileDialog{Filter="DPM JSON configuration (*.json)|*.json",CheckFileExists=true,Multiselect=false})
			{
				if(dialog.ShowDialog(this)!=DialogResult.OK)return;
				try
				{
					Configuration imported=Storage.Read(dialog.FileName),candidate=Storage.Clone(config);
					candidate.Version=Math.Max(candidate.Version,imported.Version);
					HashSet<string> assignments=new HashSet<string>();
					foreach(HotkeyManager.Binding binding in HotkeyManager.Bindings(candidate)) if(binding.Assignment.Assigned) assignments.Add(binding.Assignment.Signature);
					List<string> notices=new List<string>();
					foreach(Preset preset in imported.Presets)
					{
						if(candidate.Presets.Count>=100)throw new InvalidOperationException("Import would exceed the 100-preset limit.");
						string proposed=preset.Name; if(candidate.Presets.Any(delegate(Preset existing){return existing.Name.Equals(proposed,StringComparison.OrdinalIgnoreCase);}))
						{preset.Name=UniqueName(candidate,proposed);notices.Add(proposed+" renamed to "+preset.Name);}
						preset.Id=Guid.NewGuid().ToString("N");
						if(preset.Hotkey.Assigned&&!assignments.Add(preset.Hotkey.Signature)){notices.Add(preset.Name+": duplicate hotkey removed.");preset.Hotkey=new KeyAssignment();}
						string warning=HotkeyRules.Warning(preset.Hotkey); if(warning!=null){notices.Add(preset.Name+": "+warning+" Hotkey omitted for safety; assign it manually.");preset.Hotkey=new KeyAssignment();}
						candidate.Presets.Add(preset);
					}
					if(imported.Presets.Count==0){status.Text="No custom presets in that file.";return;}
					string message="Import "+imported.Presets.Count+" preset(s)?\r\nExisting presets and global settings will not be overwritten. Disconnected monitor targets remain unavailable until retargeted.";
					if(notices.Count>0)message+="\r\n\r\n"+string.Join("\r\n",notices.Take(15).ToArray())+(notices.Count>15?"\r\nMore notices recorded in log.":"");
					if(MessageDialog.Show(this,message,titleText,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
					foreach(string notice in notices)Storage.Log("Import: "+notice);
					if(Commit(candidate,true)){status.Text="Imported "+imported.Presets.Count+" preset(s).";RefreshList(SelectedId());}
				}
				catch(Exception error){Report("Import rejected. Existing presets were not changed.",error);}
			}
		}
		private void ExportPresets()
		{
			CancelPreview("Preview cancelled.");
			using(SaveFileDialog dialog=new SaveFileDialog{Filter="DPM JSON configuration (*.json)|*.json",FileName="DisplayPresetManager-presets.json",AddExtension=true,OverwritePrompt=true})
			{
				if(dialog.ShowDialog(this)!=DialogResult.OK)return;
				try
				{
					string path=Path.GetFullPath(dialog.FileName);
					if(Storage.IsProtectedExportPath(path))throw new InvalidOperationException("Choose an export location outside the application settings, logs and recovery files.");
					Configuration exported=Configuration.Defaults();exported.Version=config.Version;exported.Presets=Storage.Clone(config).Presets;File.WriteAllText(path,Storage.Serialize(exported),new System.Text.UTF8Encoding(false));status.Text="Presets exported.";
				}
				catch(Exception error){Report("Could not export presets.",error);}
			}
		}

		private void Settings()
		{
			try
			{
				bool oldStartup=startup.IsConfigured();
				using(SettingsDialog dialog=new SettingsDialog(config,oldStartup))
				{
					if(ShowModal(dialog)!=DialogResult.OK)return;
					Configuration candidate=Storage.Clone(config);candidate.Theme=dialog.SelectedTheme;candidate.CloseToTray=dialog.CloseToTray;
					if(dialog.StartWithWindows!=oldStartup) startup.Set(dialog.StartWithWindows);
					if(!Commit(candidate,true))
					{
						if(dialog.StartWithWindows!=oldStartup)startup.Set(oldStartup);
					}
					else {ApplyTheme();status.Text="Preferences saved.";}
				}
			}
			catch(Exception error){Report("Could not change application preferences.",error);}
		}
		private void ImportRivaTuner(bool fromBackup)
		{
			if(!CancelPreview("Preview cancelled."))return;
			try
			{
				List<LegacyRivaTuner.Scheme> schemes;
				string sourceDescription;
				if(fromBackup)
				{
					using(OpenFileDialog picker=new OpenFileDialog{Title="Select RivaTuner registry backup",Filter="Registry backup (*.reg)|*.reg",CheckFileExists=true,Multiselect=false})
					{
						if(WithSuspendedHotkeys(delegate{return picker.ShowDialog(this);})!=DialogResult.OK)return;
						schemes=RivaTunerBackup.Read(picker.FileName);
						sourceDescription=Path.GetFileName(picker.FileName);
					}
				}
				else
				{
					schemes=LegacyRivaTuner.ReadSchemes();sourceDescription="Installed registry";
				}
				if(schemes.Count==0)
				{
					MessageDialog.Show(this,fromBackup?"No saved RivaTuner 2.24 color schemes were found in this backup. Export the Color\\Devices branch or the entire RivaTuner key; a Launcher-only export does not contain scheme values.":"No saved RivaTuner 2.24 color schemes were found.",titleText); return;
				}
				using(RivaTunerImportDialog dialog=new RivaTunerImportDialog(schemes,config,dark,sourceDescription))
				{
					if(ShowModal(dialog)!=DialogResult.OK)return;
					Configuration candidate=Storage.Clone(config);
					candidate.Version=Math.Max(candidate.Version,2);
					candidate.Presets.AddRange(dialog.Result);
					if(Commit(candidate,true))
					{
						int linked=dialog.Result.Count(delegate(Preset preset){return preset.Hotkey.Assigned;});
						status.Text="Imported "+dialog.Result.Count+" RivaTuner preset(s) and "+linked+" hotkey(s). No settings applied.";
						Storage.Log(status.Text);
						RefreshList(dialog.Result[0].Id);
					}
					else MessageDialog.Show(this,status.Text,titleText,MessageBoxButtons.OK,MessageBoxIcon.Warning);
				}
			}
			catch(Exception error)
			{
				Report("RivaTuner import failed. Existing presets were not changed.",error);
				MessageDialog.Show(this,"Could not import RivaTuner presets. Existing presets were not changed.\r\n\r\nTechnical detail: "+error.Message,titleText,MessageBoxButtons.OK,MessageBoxIcon.Error);
			}
		}
		private void About()
		{
			CancelPreview("Preview cancelled.");
			MessageDialog.Show(this,"Display Preset Manager 1.0.20 Beta\r\n\r\nCopyright (C) 2026 Display Preset Manager contributors.\r\nLicensed under the GNU GPL version 3. Redistribution under the license is permitted; see LICENSE.txt in the distribution.\r\n\r\nProvided as-is, without warranty or guaranteed support, to the extent permitted by law. See README.md.\r\n\r\nBrightness, contrast and gamma presets with global hotkeys. No game-process interaction, telemetry or network access. SDR only (HDR not supported).\r\n\r\nConfiguration: "+Storage.Folder,titleText,MessageBoxButtons.OK,MessageBoxIcon.Information);
		}
		private void OpenFolder()
		{
			try { Directory.CreateDirectory(Storage.Folder);Process.Start(new ProcessStartInfo{FileName=Storage.Folder,UseShellExecute=true}); }
			catch(Exception error){Report("Could not open configuration folder.",error);}
		}
		private void OpenLogFolder()
		{
			try { Directory.CreateDirectory(Storage.LogFolder);Process.Start(new ProcessStartInfo{FileName=Storage.LogFolder,UseShellExecute=true}); }
			catch(Exception error){Report("Could not open log folder.",error);}
		}
		private void ExportLog()
		{
			CancelPreview("Preview cancelled.");
			Storage.Log("Diagnostic export requested.");
			using(SaveFileDialog dialog=new SaveFileDialog{Filter="Text log (*.log)|*.log",FileName="DisplayPresetManager-diagnostic.log",OverwritePrompt=true})
			{
				if(dialog.ShowDialog(this)!=DialogResult.OK)return;
				try
				{
					string path=Path.GetFullPath(dialog.FileName);
					if(Storage.IsProtectedExportPath(path))throw new InvalidOperationException("Choose an export location outside the application settings, logs and recovery files.");
					File.Copy(Storage.LogPath,path,true);status.Text="Diagnostic log exported.";
				}
				catch(Exception error){Report("Could not export diagnostic log.",error);}
			}
		}

		internal static bool TrayMenuNeedsRefresh(Configuration previous,Configuration candidate)
		{
			if(previous.HotkeysEnabled!=candidate.HotkeysEnabled || previous.Presets.Count!=candidate.Presets.Count)return true;
			for(int index=0;index<previous.Presets.Count;index++)
			{
				Preset before=previous.Presets[index],after=candidate.Presets[index];
				if(before.Id!=after.Id || before.Name!=after.Name)return true;
			}
			return false;
		}
		private void QueueTrayMenuRefresh()
		{
			trayMenuDirty=true;
			if(disposed || IsDisposed || Disposing || !IsHandleCreated)return;
			// Rebuild outside the clicked item's event, and never while a menu is
			// visible. Closed/Opening are fallbacks if this refresh must wait.
			try
			{
				BeginInvoke((MethodInvoker)delegate
				{
					if(!disposed && !IsDisposed && !Disposing && !trayMenu.Visible && trayMenuDirty)BuildTrayMenu();
				});
			}
			catch(InvalidOperationException)
			{
				// If the window handle is being recreated, leave the dirty flag
				// set so the next menu opening can refresh the saved entries.
				Storage.Log("Tray refresh deferred until the next opening.",LogLevel.Warning);
			}
		}
		private void BuildTrayMenu()
		{
			trayMenu.SuspendLayout();
			try
			{
				while(trayMenu.Items.Count>0){ToolStripItem old=trayMenu.Items[0];trayMenu.Items.RemoveAt(0);old.Dispose();}
				trayMenu.Items.Add("Open Display Preset Manager",null,delegate{ShowFromTray();});
				trayMenu.Items.Add(new ToolStripSeparator());
				trayMenu.Items.Add("Original",null,delegate{ApplyAction("original");});
				foreach(Preset preset in config.Presets){string id=preset.Id;trayMenu.Items.Add(preset.Name,null,delegate{ApplyAction(id);});}
				trayMenu.Items.Add(new ToolStripSeparator());trayMenu.Items.Add(config.HotkeysEnabled?"Disable hotkeys":"Enable hotkeys",null,delegate{ToggleHotkeys();});
				trayMenu.Items.Add("Exit (restore Original)",null,delegate{ExitApp();});
				Theme.ApplyMenu(trayMenu,dark);
				trayMenuDirty=false;
			}
			finally{trayMenu.ResumeLayout(true);}
			Storage.Log("Tray menu populated with "+config.Presets.Count+" saved preset(s).");
		}
		private void HideToTray(){Hide();}
		private void ShowFromTray(){Show();WindowState=FormWindowState.Normal;Activate();ApplyTheme();}
		private void ExitApp(){exitRequested=true;Close();}
		private void ApplyTheme(bool force=true)
		{
			if(applyingTheme)return;
			bool nextDark=Theme.Dark(config.Theme), highContrast=SystemInformation.HighContrast;
			int[] themeColors=new[]{
				ThemePalette.Window(nextDark),ThemePalette.Card(nextDark),ThemePalette.Input(nextDark),
				ThemePalette.Text(nextDark),ThemePalette.Muted(nextDark),ThemePalette.Border(nextDark),
				ThemePalette.Accent(nextDark),ThemePalette.Selection(nextDark),
				SystemColors.Menu,SystemColors.MenuText,SystemColors.HighlightText,SystemColors.WindowText
			}.Select(delegate(Color color){return color.ToArgb();}).ToArray();
			// A settings notification is not necessarily a change of appearance.
			// Avoid recolouring and invalidating every child for unrelated messages.
			if(!force && appliedThemeColors!=null && dark==nextDark &&
				appliedHighContrast==highContrast && appliedThemeColors.SequenceEqual(themeColors))return;
			applyingTheme=true;
			bool wasSuppressed=suppress;
			suppress=true;
			try
			{
				ClearPresetTooltip();
				Theme.Preference=config.Theme; dark=nextDark; Theme.Apply(this,dark);
				using (Graphics graphics=list.CreateGraphics()) list.ItemHeight=Math.Max(1,(int)Math.Round(64f*graphics.DpiY/96f));
				Theme.ApplyMenu(settingsMenu,dark); Theme.ApplyMenu(trayMenu,dark); WindowAppearance.ApplyCaption(this,dark);
				appliedThemeColors=themeColors; appliedHighContrast=highContrast;
			}
			finally{suppress=wasSuppressed;applyingTheme=false;}
		}
		protected override void WndProc(ref Message message)
		{
			if(ready&&message.Msg==0x0312&&!editing)
			{
				HotkeyManager.Binding binding=hotkeys.Lookup(message.WParam.ToInt32());
				if(binding!=null)
				{
					Preset activePreset=FindPreset(binding.Id);
					Storage.Log("Global hotkey: "+(activePreset==null?binding.Name:activePreset.Name)+" ("+binding.Assignment+")");
					if(binding.Id=="toggle")ToggleHotkeys();
					else if(config.HotkeysEnabled)ApplyAction(binding.Id);
					return;
				}
			}
			base.WndProc(ref message);
			if(ready&&(message.Msg==0x001A||message.Msg==0x0015||message.Msg==0x031A))ApplyTheme(false);
			if(ready&&message.Msg==0x007E){displayChanged=true;timer.Start();Storage.Log("Display mode/topology changed; no preset automatically reapplied.");}
		}
		protected override void OnFormClosing(FormClosingEventArgs arguments)
		{
			if(arguments.CloseReason==CloseReason.UserClosing&&!exitRequested&&config.CloseToTray){arguments.Cancel=true;HideToTray();return;}
			preview=null;pending=false;
			try{session.RestoreAll(false);Storage.Log("Closing application: original display settings restored or no adjustments were active.");}
			catch(Exception error)
			{
				Report("Restoration incomplete; recovery records retained.",error);
				if(arguments.CloseReason==CloseReason.UserClosing&&MessageDialog.Show(this,error.Message+"\r\n\r\nExit anyway? Recovery records will remain for the next launch.",titleText,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)
				{arguments.Cancel=true;exitRequested=false;ShowFromTray();ShowSelection();return;}
			}
			timer.Stop();hotkeys.ReleaseAll();tray.Visible=false;base.OnFormClosing(arguments);
		}
		protected override void Dispose(bool disposing)
		{
			if(disposing&&!disposed)
			{
				disposed=true;
				try{if(session.AnyModified)session.RestoreAll(false);}catch(Exception error){Storage.Log("Final restoration failed; recovery retained: "+error.Message,LogLevel.Error);}
				timer.Dispose();tray.Dispose();trayMenu.Dispose();settingsMenu.Dispose();tips.Dispose();
			}
			base.Dispose(disposing);
		}
	}
}

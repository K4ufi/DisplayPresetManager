// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DisplayPresetManager
{
	internal static class Theme
	{
		// Startup dialogs must honor the saved preference before the main form exists.
		internal static string Preference = "System";
		internal static void LoadSavedPreference()
		{
			Preference = "System";
			foreach (string path in new[] { Storage.ConfigPath, Storage.BackupPath })
			{
				try { Preference = Storage.Read(path).Theme; return; }
				catch (Exception) { } // Read-only: normal configuration recovery handles errors.
			}
		}

		internal static bool Dark(string preference)
		{
			if (SystemInformation.HighContrast) return false;
			if (preference == "Dark") return true;
			if (preference == "Light") return false;
			try
			{
				using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
					return key != null && Convert.ToInt32(key.GetValue("AppsUseLightTheme", 1)) == 0;
			}
			catch (Exception) { return false; }
		}
		internal static void Apply(Control control, bool dark)
		{
			Apply(control,dark,ThemePalette.Window(dark));
		}
		private static void Apply(Control control, bool dark, Color surface)
		{
			SurfaceCard card = control as SurfaceCard;
			if (card != null) { card.Dark = dark; surface = ThemePalette.Card(dark); }
			control.BackColor = surface;
			control.ForeColor = control is Label && (control.Tag as string) == "muted" ? ThemePalette.Muted(dark) : ThemePalette.Text(dark);
			ThemedButton button = control as ThemedButton;
			if (button != null) button.Dark = dark;
			else if (control is ThemedSwitch) ((ThemedSwitch)control).Dark = dark;
			else if (control is ThemedCheckBox) ((ThemedCheckBox)control).Dark = dark;
			else if (control is ThemedCaptureField) ((ThemedCaptureField)control).Dark = dark;
			else if (control is ThemedTrackBar) ((ThemedTrackBar)control).Dark = dark;
			else if (control is ComboBox) WindowAppearance.StyleComboBox((ComboBox)control,dark);
			else if (control is TextBox || control is ListView || (control is ListBox && ((ListBox)control).BorderStyle != BorderStyle.None))
			{
				control.BackColor = ThemePalette.Input(dark);
				if (SystemInformation.HighContrast) control.ForeColor = SystemColors.WindowText;
			}
			foreach (Control child in control.Controls) Apply(child,dark,surface);
			control.Invalidate();
		}
		internal static void ApplyMenu(ToolStripDropDownMenu menu, bool dark)
		{
			menu.ShowImageMargin = false;
			menu.ShowCheckMargin = false;
			menu.BackColor = SystemInformation.HighContrast ? SystemColors.Menu : ThemePalette.Card(dark);
			menu.ForeColor = SystemInformation.HighContrast ? SystemColors.MenuText : ThemePalette.Text(dark);
			menu.Renderer = SystemInformation.HighContrast ? (ToolStripRenderer)new ToolStripSystemRenderer() : new ThemedMenuRenderer(dark);
			foreach (ToolStripItem item in menu.Items)
			{
				item.ForeColor=menu.ForeColor;
				ToolStripMenuItem parent=item as ToolStripMenuItem;
				if(parent!=null && parent.HasDropDownItems)
				{
					ToolStripDropDownMenu child=parent.DropDown as ToolStripDropDownMenu;
					if(child!=null){ child.Font=menu.Font; ApplyMenu(child,dark); }
				}
			}
			menu.Invalidate();
		}
		internal static void PrepareDialog(Form dialog, bool dark, Icon icon)
		{
			dialog.Icon = icon; Apply(dialog, dark);
			dialog.Shown += delegate { WindowAppearance.ApplyCaption(dialog, dark); };
		}
		internal static ThemedButton Button(string text, int width, EventHandler handler)
		{
			ThemedButton button = new ThemedButton { Text = text, Width = width };
			if (handler != null) button.Click += handler;
			return button;
		}
		internal static FlowLayoutPanel Flow()
		{
			return new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = Padding.Empty, WrapContents = false };
		}

		// At high Windows scaling the physical work area can be smaller than the
		// intended layout. Keep the logical design size and permit scrolling instead
		// of compressing card rows or making action buttons inaccessible.
		internal static Size ContentSize(Size viewport,Size minimum,int verticalBar,int horizontalBar)
		{
			bool horizontal=minimum.Width>viewport.Width, vertical=minimum.Height>viewport.Height;
			// A scrollbar can cause the other one to become necessary.
			for(int iteration=0;iteration<2;iteration++)
			{
				horizontal=minimum.Width>viewport.Width-(vertical?verticalBar:0);
				vertical=minimum.Height>viewport.Height-(horizontal?horizontalBar:0);
			}
			return new Size(Math.Max(minimum.Width,viewport.Width-(vertical?verticalBar:0)),
				Math.Max(minimum.Height,viewport.Height-(horizontal?horizontalBar:0)));
		}
		internal static void AttachLayout(Form form,Control layout,Size logicalMinimum)
		{
			Panel viewport=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Margin=Padding.Empty,Padding=Padding.Empty,BorderStyle=BorderStyle.None};
			layout.Dock=DockStyle.None;layout.Anchor=AnchorStyles.Top|AnchorStyles.Left;layout.Margin=Padding.Empty;
			layout.Location=Point.Empty;layout.Size=form.ClientSize;
			viewport.Controls.Add(layout);form.Controls.Add(viewport);
			bool loaded=false,resizing=false;
			Size physicalMinimum=Size.Empty;
			Action arrange=delegate
			{
				if(!loaded||resizing||viewport.IsDisposed)return;
				resizing=true;
				try
				{
					Size size=ContentSize(viewport.Size,physicalMinimum,SystemInformation.VerticalScrollBarWidth,SystemInformation.HorizontalScrollBarHeight);
					Point scroll=viewport.AutoScrollPosition;
					layout.SetBounds(scroll.X,scroll.Y,size.Width,size.Height);
				}
				finally{resizing=false;}
			};
			viewport.SizeChanged+=delegate{arrange();};
			form.Load+=delegate
			{
				// WinForms has applied the form's DPI scaling before Load. Do not
				// scale its controls a second time; only establish the viewport limit.
				float scaleX,scaleY;
				using(Graphics graphics=form.CreateGraphics()){scaleX=graphics.DpiX/96f;scaleY=graphics.DpiY/96f;}
				physicalMinimum=new Size((int)Math.Ceiling(logicalMinimum.Width*scaleX),(int)Math.Ceiling(logicalMinimum.Height*scaleY));
				Rectangle area=Screen.FromControl(form).WorkingArea;
				Size limit=new Size(Math.Max(1,area.Width-16),Math.Max(1,area.Height-16));
				Size minimum=form.MinimumSize;
				if(!minimum.IsEmpty)form.MinimumSize=new Size(Math.Min(minimum.Width,limit.Width),Math.Min(minimum.Height,limit.Height));
				Size fitted=new Size(Math.Min(form.Width,limit.Width),Math.Min(form.Height,limit.Height));
				if(form.Size!=fitted)form.Size=fitted;
				form.Location=new Point(Math.Max(area.Left,Math.Min(area.Right-form.Width,form.Left)),
					Math.Max(area.Top,Math.Min(area.Bottom-form.Height,form.Top)));
				viewport.AutoScrollMinSize=physicalMinimum;loaded=true;arrange();
			};
		}
	}

	// Only application-owned messages: file pickers and OS/security prompts remain native.
	internal static class MessageDialog
	{
		internal static DialogResult Show(string message, string title,
			MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.Information,
			MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
		{
			return Show(null,message,title,buttons,icon,defaultButton);
		}

		internal static DialogResult Show(Form owner, string message, string title,
			MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.Information,
			MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
		{
			try { return ShowThemed(owner,message,title,buttons,icon,defaultButton); }
			catch (Exception error)
			{
				// Critical confirmations must remain available if themed rendering fails.
				Storage.Log("Themed message could not open; using Windows message box: " + error.Message,LogLevel.Warning);
				return owner != null && !owner.IsDisposed
					? MessageBox.Show(owner,message,title,buttons,icon,defaultButton)
					: MessageBox.Show(message,title,buttons,icon,defaultButton);
			}
		}

		private static DialogResult ShowThemed(Form owner, string message, string title,
			MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
		{
			if (buttons != MessageBoxButtons.OK && buttons != MessageBoxButtons.YesNo)
				throw new NotSupportedException("Unsupported message buttons.");
			bool hasOwner = owner != null && !owner.IsDisposed && owner.Visible && owner.WindowState != FormWindowState.Minimized;
			bool dark = Theme.Dark(Theme.Preference);
			Rectangle workArea = (hasOwner ? Screen.FromControl(owner) : Screen.FromPoint(Cursor.Position)).WorkingArea;
			Icon messageIcon = icon == MessageBoxIcon.Warning ? SystemIcons.Warning :
				icon == MessageBoxIcon.Error ? SystemIcons.Error :
				icon == MessageBoxIcon.Question ? SystemIcons.Question :
				icon == MessageBoxIcon.Information ? SystemIcons.Information : null;
			using (Font dialogFont = new Font("Segoe UI",10))
			using (Bitmap iconImage = messageIcon == null ? null : messageIcon.ToBitmap())
			using (Form dialog = new Form
			{
				Text = title, Font = dialogFont, AutoScaleMode = AutoScaleMode.None,
				FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
				ShowIcon = false, ShowInTaskbar = !hasOwner, StartPosition = FormStartPosition.Manual
			})
			{
				// Measure in physical pixels once, using the same DPI as the dialog.
				float dpi;
				using (Graphics graphics = dialog.CreateGraphics()) dpi = graphics.DpiX;
				Func<int,int> pixels = delegate(int logical) { return Math.Max(1,(int)Math.Round(logical*dpi/96f)); };
				int padding = pixels(16), gap = iconImage == null ? 0 : pixels(14);
				int iconWidth = iconImage == null ? 0 : pixels(32);
				int buttonWidth = pixels(94), buttonHeight = pixels(34), buttonGap = pixels(8);
				int width = Math.Max(pixels(220),Math.Min(pixels(520),workArea.Width-pixels(40)));
				int textLeft = padding+iconWidth+gap, textWidth = width-textLeft-padding;
				Size measured;
				using (Graphics graphics = dialog.CreateGraphics())
					measured = TextRenderer.MeasureText(graphics,message,dialogFont,new Size(textWidth,int.MaxValue),
						TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
				int desiredHeight = Math.Max(iconWidth,measured.Height+pixels(12));
				int maximumHeight = Math.Max(pixels(70),Math.Min(pixels(450),workArea.Height-pixels(140)));
				int messageHeight = Math.Min(desiredHeight,maximumHeight);
				int buttonsTop = padding+messageHeight+pixels(16);
				dialog.ClientSize = new Size(width,buttonsTop+buttonHeight+padding);

				if (iconImage != null)
				{
					PictureBox picture = new PictureBox { Image = iconImage, SizeMode = PictureBoxSizeMode.Zoom,
						Bounds = new Rectangle(padding,padding,iconWidth,iconWidth), TabStop = false };
					picture.AccessibleName = icon.ToString();
					dialog.Controls.Add(picture);
				}

				Rectangle textBounds = new Rectangle(textLeft,padding,textWidth,messageHeight);
				TextBox scrollText = null;
				if (desiredHeight <= maximumHeight && measured.Width <= textWidth)
				{
					Label label = new Label { Text = message, Bounds = textBounds, UseMnemonic = false, AutoSize = false };
					dialog.Controls.Add(label);
				}
				else
				{
					// Long errors/recovery reports remain accessible and copyable.
					scrollText = new TextBox { Text = message, Bounds = textBounds, Multiline = true,
						ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle,
						AccessibleName = "Message details" };
					dialog.Controls.Add(scrollText);
				}

				ThemedButton cancel = Theme.Button(buttons == MessageBoxButtons.YesNo ? "No" : "OK",buttonWidth,null);
				cancel.DialogResult = buttons == MessageBoxButtons.YesNo ? DialogResult.No : DialogResult.OK;
				cancel.SetBounds(width-padding-buttonWidth,buttonsTop,buttonWidth,buttonHeight);
				dialog.Controls.Add(cancel);
				dialog.CancelButton = cancel;
				ThemedButton preferred = cancel;
				if (buttons == MessageBoxButtons.YesNo)
				{
					ThemedButton yes = Theme.Button("Yes",buttonWidth,null);
					yes.DialogResult = DialogResult.Yes;
					yes.SetBounds(cancel.Left-buttonGap-buttonWidth,buttonsTop,buttonWidth,buttonHeight);
					yes.TabIndex = 0; cancel.TabIndex = 1;
					dialog.Controls.Add(yes);
					if (defaultButton == MessageBoxDefaultButton.Button1) preferred = yes;
				}
				dialog.AcceptButton = preferred;
				dialog.ActiveControl = preferred;
				if (scrollText != null) scrollText.TabIndex = 2;

				Theme.Apply(dialog,dark);
				Rectangle center = hasOwner ? owner.Bounds : workArea;
				dialog.Location = new Point(
					Math.Max(workArea.Left,Math.Min(workArea.Right-dialog.Width,center.Left+(center.Width-dialog.Width)/2)),
					Math.Max(workArea.Top,Math.Min(workArea.Bottom-dialog.Height,center.Top+(center.Height-dialog.Height)/2)));
				WindowAppearance.ApplyCaption(dialog,dark);
				dialog.Shown += delegate { WindowAppearance.ApplyCaption(dialog,dark); preferred.Focus(); };
				DialogResult result = hasOwner ? dialog.ShowDialog(owner) : dialog.ShowDialog();
				// X and Escape never approve a Yes/No action.
				return buttons == MessageBoxButtons.YesNo
					? (result == DialogResult.Yes ? DialogResult.Yes : DialogResult.No) : DialogResult.OK;
			}
		}
	}

	internal sealed class InputDialog : Form
	{
		private readonly TextBox entry = new TextBox();
		internal string Value { get { return entry.Text.Trim(); } }
		internal InputDialog(string title, string initial,Func<string,string> validate)
		{
			Text = title; Font = new Font("Segoe UI", 10); StartPosition = FormStartPosition.CenterParent;
			AutoScaleDimensions=new SizeF(96,96); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(470, 190); FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
			TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(12) };
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute,26)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute,38)); layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
			layout.Controls.Add(new Label { Text = "Preset name", Dock = DockStyle.Fill },0,0);
			entry.Dock = DockStyle.Fill; entry.Text = initial; entry.MaxLength = 64; layout.Controls.Add(entry,0,1);
			Label feedback=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.TopLeft,Tag="muted"};
			layout.Controls.Add(feedback,0,2);
			FlowLayoutPanel row = Theme.Flow(); row.FlowDirection = FlowDirection.RightToLeft;
			ThemedButton ok = Theme.Button("Save",100,null); ok.Primary = true;
			Action update=delegate
			{
				string problem=validate(Value);
				feedback.Text=problem??"";
				ok.Enabled=problem==null;
			};
			entry.TextChanged+=delegate{update();};
			ok.Click+=delegate
			{
				update();
				if(ok.Enabled){DialogResult=DialogResult.OK;Close();}
			};
			ThemedButton cancel = Theme.Button("Cancel",100,null); cancel.DialogResult = DialogResult.Cancel;
			row.Controls.Add(ok); row.Controls.Add(cancel); layout.Controls.Add(row,0,3);
			Theme.AttachLayout(this,layout,new Size(470,190)); AcceptButton = ok; CancelButton = cancel;
			update();
			Shown += delegate { entry.SelectAll(); entry.Focus(); };
		}
	}

	// Captures key choices only while this control has focus; no keyboard hook.
	internal sealed class CaptureBox : TextBox
	{
		internal Action<Keys> Captured;
		protected override bool ProcessCmdKey(ref Message message, Keys keyData)
		{
			Keys key = keyData & Keys.KeyCode;
			if (keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab)) return base.ProcessCmdKey(ref message, keyData);
			if (key == Keys.ControlKey || key == Keys.Menu || key == Keys.ShiftKey || key == Keys.LWin || key == Keys.RWin) return true;
			if (Captured != null) Captured(keyData);
			return true;
		}
		protected override void OnKeyDown(KeyEventArgs arguments)
		{
			Keys key = arguments.KeyCode;
			if (key != Keys.ControlKey && key != Keys.Menu && key != Keys.ShiftKey && key != Keys.LWin && key != Keys.RWin && Captured != null)
				Captured(arguments.KeyData);
			arguments.SuppressKeyPress = true; base.OnKeyDown(arguments);
		}
	}

	// One reusable shortcut input, used for both assignments in the same editor.
	internal sealed class HotkeySelectionPanel : TableLayoutPanel
	{
		private readonly CheckBox ctrl = new ThemedCheckBox { Text = "Ctrl", Width = 60 }, alt = new ThemedCheckBox { Text = "Alt", Width = 54 }, shift = new ThemedCheckBox { Text = "Shift", Width = 69 }, win = new ThemedCheckBox { Text = "Win", Width = 62 };
		private readonly ComboBox key = new ThemedDropDown { DropDownStyle = ComboBoxStyle.DropDownList, Width = 165, Margin = new Padding(6,5,3,3) };
		private readonly Label validation = new Label { Dock = DockStyle.Fill };
		private readonly CaptureBox capture = new CaptureBox { ReadOnly = true, Text = "Click here, then press a combination" };
		private string captureError;
		private bool updating;
		internal event EventHandler SelectionChanged;

		internal HotkeySelectionPanel(string title, KeyAssignment current)
		{
			Dock = DockStyle.Fill; Margin = Padding.Empty; ColumnCount = 1; RowCount = 4;
			RowStyles.Add(new RowStyle(SizeType.Absolute,30));
			RowStyles.Add(new RowStyle(SizeType.Absolute,40));
			RowStyles.Add(new RowStyle(SizeType.Absolute,42));
			RowStyles.Add(new RowStyle(SizeType.Percent,100));
			Controls.Add(new Label { Text = title, Font = new Font("Segoe UI",11,FontStyle.Bold), Dock = DockStyle.Fill, AutoEllipsis = true },0,0);
			capture.AccessibleName = title + " shortcut capture"; key.AccessibleName = title + " key";
			ctrl.AccessibleName = title + " Ctrl"; alt.AccessibleName = title + " Alt"; shift.AccessibleName = title + " Shift"; win.AccessibleName = title + " Win";
			Controls.Add(new ThemedCaptureField(capture) { Dock = DockStyle.Fill, Margin = new Padding(0,0,0,4) },0,1);
			FlowLayoutPanel row = Theme.Flow();
			key.FormattingEnabled=true;
			key.Format += delegate(object sender,ListControlConvertEventArgs arguments)
			{
				if(arguments.ListItem is Keys) arguments.Value=HotkeyRules.KeyName((Keys)arguments.ListItem);
			};
			foreach (Keys item in HotkeyRules.KeysList()) key.Items.Add(item);
			row.Controls.AddRange(new Control[]{ctrl,alt,shift,win,key}); Controls.Add(row,0,2);
			Controls.Add(validation,0,3);
			ctrl.Checked = (current.Modifiers & 2)!=0; alt.Checked = (current.Modifiers & 1)!=0; shift.Checked = (current.Modifiers & 4)!=0; win.Checked = (current.Modifiers & 8)!=0;
			key.SelectedItem = (Keys)current.Key; if (key.SelectedIndex < 0) key.SelectedIndex = 0;
			EventHandler changed = delegate { if (!updating) { captureError = null; NotifySelectionChanged(); } };
			ctrl.CheckedChanged += changed; alt.CheckedChanged += changed; shift.CheckedChanged += changed; win.CheckedChanged += changed; key.SelectedIndexChanged += changed;
			capture.Captured = delegate(Keys combination)
			{
				updating = true;
				try
				{
					Keys baseKey = combination & Keys.KeyCode;
					if (!key.Items.Contains(baseKey))
					{
						captureError = "This key is not supported. Choose another combination.";
					}
					else
					{
						captureError = null; ctrl.Checked = (combination & Keys.Control)!=0; alt.Checked = (combination & Keys.Alt)!=0; shift.Checked = (combination & Keys.Shift)!=0; win.Checked = false;
						key.SelectedItem = baseKey;
					}
				}
				finally { updating = false; NotifySelectionChanged(); }
			};
		}

		private void NotifySelectionChanged()
		{
			if (SelectionChanged != null) SelectionChanged(this,EventArgs.Empty);
		}
		internal KeyAssignment Selection()
		{
			Keys selected = key.SelectedItem == null ? Keys.None : (Keys)key.SelectedItem;
			return new KeyAssignment { Key = (int)selected, Modifiers = selected == Keys.None ? 0u : (ctrl.Checked ? 2u : 0u)|(alt.Checked ? 1u : 0u)|(shift.Checked ? 4u : 0u)|(win.Checked ? 8u : 0u) };
		}
		internal string InputError(KeyAssignment assignment)
		{
			return captureError ?? HotkeyRules.Block(assignment);
		}
		internal void ShowValidation(KeyAssignment assignment, string error)
		{
			string warning = HotkeyRules.Warning(assignment);
			string captureText=assignment.Assigned ? assignment.ToString() : "Click here, then press a combination";
			if(capture.Text!=captureText)capture.Text=captureText;
			validation.Text = error != null ? "Cannot use this shortcut: " + error : warning != null ? "Warning: " + warning : assignment.Assigned ? "Available within Display Preset Manager. Windows registration is checked when applying." : "None — no hotkey assigned.";
			bool dark = Theme.Dark(Theme.Preference);
			Color errorColor = dark ? Color.FromArgb(255,155,148) : Color.Maroon;
			Color warningColor = dark ? Color.FromArgb(245,207,133) : Color.FromArgb(120,74,0);
			validation.ForeColor = SystemInformation.HighContrast ? ForeColor : error != null ? errorColor : warning != null ? warningColor : ForeColor;
			key.ForeColor = SystemInformation.HighContrast || error == null ? ForeColor : errorColor;
			capture.ForeColor=SystemInformation.HighContrast ? SystemColors.WindowText :
				assignment.Assigned ? ThemePalette.Text(dark) : ThemePalette.Muted(dark);
		}
		internal void FocusCapture() { capture.Focus(); capture.SelectionStart=capture.Text.Length; capture.SelectionLength=0; }
	}

	internal sealed class HotkeyEditor : Form
	{
		private readonly HotkeySelectionPanel presetEditor, toggleEditor;
		private readonly ThemedButton apply;
		private readonly string presetName, presetId;
		private readonly KeyAssignment originalPresetKey, originalToggleKey;
		private readonly List<HotkeyManager.Binding> existing;
		internal KeyAssignment PresetResult { get; private set; }
		internal KeyAssignment ToggleResult { get; private set; }

		internal HotkeyEditor(string title, string identity, KeyAssignment presetCurrent, KeyAssignment toggleCurrent, List<HotkeyManager.Binding> bindings)
		{
			presetName = title; presetId = identity; originalPresetKey = presetCurrent; originalToggleKey = toggleCurrent; existing = bindings;
			Text = "Assign hotkeys — " + title; StartPosition = FormStartPosition.CenterParent;
			Font = new Font("Segoe UI",10); AutoScaleDimensions=new SizeF(96,96); AutoScaleMode = AutoScaleMode.Dpi;
			DoubleBuffered=true; ClientSize = new Size(580,546); FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
			TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 5 };
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent,50));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute,12));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent,50));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
			layout.Controls.Add(new Label { Text = "Press a combination or select its modifiers and key. Select None to clear a shortcut.", Dock = DockStyle.Fill, Tag = "muted", TextAlign=ContentAlignment.MiddleLeft, Margin=new Padding(5,0,5,0) },0,0);
			presetEditor = new HotkeySelectionPanel("Preset: " + title,presetCurrent);
			toggleEditor = new HotkeySelectionPanel("Enable/disable all preset hotkeys (optional)",toggleCurrent);
			SurfaceCard presetCard = new SurfaceCard { Dock = DockStyle.Fill, Padding = new Padding(14,12,14,12), Margin = Padding.Empty };
			SurfaceCard toggleCard = new SurfaceCard { Dock = DockStyle.Fill, Padding = new Padding(14,12,14,12), Margin = Padding.Empty };
			presetCard.Controls.Add(presetEditor); toggleCard.Controls.Add(toggleEditor);
			layout.Controls.Add(presetCard,0,1); layout.Controls.Add(toggleCard,0,3);
			FlowLayoutPanel buttons = Theme.Flow(); buttons.FlowDirection = FlowDirection.RightToLeft;
			apply = Theme.Button("Apply",100,delegate { Save(); }); apply.Primary = true;
			ThemedButton cancel = Theme.Button("Cancel",100,null); cancel.DialogResult = DialogResult.Cancel;
			buttons.Controls.Add(apply); buttons.Controls.Add(cancel); layout.Controls.Add(buttons,0,4); Theme.AttachLayout(this,layout,new Size(580,546)); CancelButton = cancel;
			presetEditor.SelectionChanged += delegate { ValidateSelections(); };
			toggleEditor.SelectionChanged += delegate { ValidateSelections(); };
			ValidateSelections();
			Shown += delegate { ValidateSelections(); presetEditor.FocusCapture(); };
		}

		private bool ValidateSelections()
		{
			KeyAssignment preset = presetEditor.Selection(), toggle = toggleEditor.Selection();
			// Compare the two proposed keys to each other, not their old saved values.
			// Other presets still participate in the normal conflict check.
			string presetError = presetEditor.InputError(preset) ?? HotkeyManager.ConflictForEdit(presetId,preset,toggle,"Enable/disable hotkeys",existing);
			string toggleError = toggleEditor.InputError(toggle) ?? HotkeyManager.ConflictForEdit(presetId,toggle,preset,presetName,existing);
			presetEditor.ShowValidation(preset,presetError);
			toggleEditor.ShowValidation(toggle,toggleError);
			apply.Enabled = presetError == null && toggleError == null;
			return apply.Enabled;
		}

		private void Save()
		{
			if (!ValidateSelections()) return;
			KeyAssignment preset = presetEditor.Selection(), toggle = toggleEditor.Selection();
			List<string> warnings = new List<string>();
			string presetWarning = HotkeyRules.Warning(preset), toggleWarning = HotkeyRules.Warning(toggle);
			if (preset.Signature != originalPresetKey.Signature && presetWarning != null) warnings.Add(presetName + ": " + presetWarning);
			if (toggle.Signature != originalToggleKey.Signature && toggleWarning != null) warnings.Add("Enable/disable hotkeys: " + toggleWarning);
			if (warnings.Count > 0 && MessageDialog.Show(this, string.Join("\r\n\r\n",warnings.ToArray()) + "\r\n\r\nAssign anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
			PresetResult = preset; ToggleResult = toggle; DialogResult = DialogResult.OK; Close();
		}
	}

	internal sealed class SettingsDialog : Form
	{
		private readonly ComboBox theme = new ThemedDropDown { DropDownStyle = ComboBoxStyle.DropDownList, Width = 175 };
		private readonly CheckBox close = new ThemedCheckBox { Text = "Close (X) minimizes to tray", Dock=DockStyle.Fill };
		private readonly CheckBox startup = new ThemedCheckBox { Text = "Start with Windows (in tray, Original settings)", Dock=DockStyle.Fill };
		internal string SelectedTheme { get { return theme.SelectedIndex == 1 ? "Dark" : theme.SelectedIndex == 2 ? "Light" : "System"; } }
		internal bool CloseToTray { get { return close.Checked; } }
		internal bool StartWithWindows { get { return startup.Checked; } }
		internal SettingsDialog(Configuration configuration, bool starts)
		{
			Text = "Settings"; StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI",10); AutoScaleDimensions=new SizeF(96,96); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(520,278); FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
			TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(14) };
			for (int index=0;index<4;index++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
			FlowLayoutPanel row = Theme.Flow(); row.Controls.Add(new Label { Text = "Appearance", Width = 130, TextAlign = ContentAlignment.MiddleLeft, Height = 28 });
			theme.Items.AddRange(new object[]{"Follow Windows","Dark","Light"}); theme.SelectedIndex = configuration.Theme == "Dark" ? 1 : configuration.Theme == "Light" ? 2 : 0; row.Controls.Add(theme); layout.Controls.Add(row,0,0);
			close.Checked = configuration.CloseToTray; startup.Checked = starts; layout.Controls.Add(close,0,1); layout.Controls.Add(startup,0,2);
			ThemedButton reset = Theme.Button("Restore preference defaults",240,delegate { theme.SelectedIndex = 0; close.Checked = true; startup.Checked = false; }); layout.Controls.Add(reset,0,3);
			layout.Controls.Add(new Label { Text = "Restoring preference defaults keeps all presets and hotkey assignments.", Dock = DockStyle.Fill },0,4);
			FlowLayoutPanel buttons = Theme.Flow(); buttons.FlowDirection = FlowDirection.RightToLeft;
			ThemedButton save = Theme.Button("Save",100,null); save.Primary = true; save.DialogResult = DialogResult.OK; ThemedButton cancel = Theme.Button("Cancel",100,null); cancel.DialogResult = DialogResult.Cancel;
			buttons.Controls.Add(save); buttons.Controls.Add(cancel); layout.Controls.Add(buttons,0,5); Theme.AttachLayout(this,layout,new Size(520,278)); AcceptButton=save; CancelButton=cancel;
		}
	}
}

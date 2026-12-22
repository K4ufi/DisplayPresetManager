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
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DisplayPresetManager
{
	// Display Preset Manager's own restrained palette, shared by every surface.
	internal static class ThemePalette
	{
		internal static Color Window(bool dark) { return SystemInformation.HighContrast ? SystemColors.Control : dark ? Color.FromArgb(26,29,33) : Color.FromArgb(241,244,248); }
		internal static Color Card(bool dark) { return SystemInformation.HighContrast ? SystemColors.Control : dark ? Color.FromArgb(35,39,45) : Color.White; }
		internal static Color Input(bool dark) { return SystemInformation.HighContrast ? SystemColors.Window : dark ? Color.FromArgb(44,49,56) : Color.FromArgb(249,250,252); }
		internal static Color Text(bool dark) { return SystemInformation.HighContrast ? SystemColors.ControlText : dark ? Color.FromArgb(237,241,245) : Color.FromArgb(29,38,49); }
		internal static Color Muted(bool dark) { return SystemInformation.HighContrast ? SystemColors.ControlText : dark ? Color.FromArgb(174,184,196) : Color.FromArgb(86,100,116); }
		internal static Color Border(bool dark) { return SystemInformation.HighContrast ? SystemColors.WindowText : dark ? Color.FromArgb(53,60,69) : Color.FromArgb(216,224,233); }
		internal static Color Accent(bool dark) { return SystemInformation.HighContrast ? SystemColors.Highlight : dark ? Color.FromArgb(126,185,234) : Color.FromArgb(36,102,171); }
		internal static Color Selection(bool dark) { return SystemInformation.HighContrast ? SystemColors.Highlight : dark ? Color.FromArgb(45,65,84) : Color.FromArgb(227,239,251); }
	}

	internal static class RoundedSurface
	{
		// Filled triangle with short quadratic curves smoothing each vertex.
		// The same geometry is mirrored for the downward reorder icon.
		internal static GraphicsPath Triangle(float centerX, float centerY, float width, float height, float rounding, bool down)
		{
			float vertical = down ? -1f : 1f;
			PointF[] vertices = new[]{
				new PointF(centerX,centerY-vertical*height/2f),
				new PointF(centerX+width/2f,centerY+vertical*height/2f),
				new PointF(centerX-width/2f,centerY+vertical*height/2f)
			};
			GraphicsPath path = new GraphicsPath();
			for (int index=0;index<vertices.Length;index++)
			{
				PointF vertex = vertices[index];
				PointF before = Towards(vertex,vertices[(index+2)%3],rounding);
				PointF after = Towards(vertex,vertices[(index+1)%3],rounding);
				if (index>0) path.AddLine(path.GetLastPoint(),before);
				path.AddBezier(before,Interpolate(before,vertex,2f/3f),Interpolate(after,vertex,2f/3f),after);
			}
			path.CloseFigure();
			return path;
		}
		private static PointF Towards(PointF start, PointF end, float distance)
		{
			float deltaX=end.X-start.X, deltaY=end.Y-start.Y;
			float length=(float)Math.Sqrt(deltaX*deltaX+deltaY*deltaY);
			return length>0 ? Interpolate(start,end,Math.Min(0.45f,distance/length)) : start;
		}
		private static PointF Interpolate(PointF start, PointF end, float fraction)
		{
			return new PointF(start.X+(end.X-start.X)*fraction,start.Y+(end.Y-start.Y)*fraction);
		}
		internal static GraphicsPath PathFor(RectangleF bounds, float radius)
		{
			GraphicsPath path = new GraphicsPath();
			float diameter = Math.Min(radius*2f,Math.Min(bounds.Width,bounds.Height));
			if (diameter < 1f) { path.AddRectangle(bounds); return path; }
			path.AddArc(bounds.Left,bounds.Top,diameter,diameter,180,90);
			path.AddArc(bounds.Right-diameter,bounds.Top,diameter,diameter,270,90);
			path.AddArc(bounds.Right-diameter,bounds.Bottom-diameter,diameter,diameter,0,90);
			path.AddArc(bounds.Left,bounds.Bottom-diameter,diameter,diameter,90,90);
			path.CloseFigure();
			return path;
		}
	}

	// A panel with a softly rounded surface. Content keeps the normal WinForms
	// layout and accessibility system; padding keeps children out of the corners.
	internal sealed class SurfaceCard : Panel
	{
		internal bool Dark;
		internal SurfaceCard()
		{
			SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,true);
		}
		protected override void OnPaintBackground(PaintEventArgs arguments)
		{
			if (SystemInformation.HighContrast || ClientSize.Width < 2 || ClientSize.Height < 2)
			{
				base.OnPaintBackground(arguments); return;
			}
			arguments.Graphics.Clear(Parent != null ? Parent.BackColor : ThemePalette.Window(Dark));
			SmoothingMode previous = arguments.Graphics.SmoothingMode;
			arguments.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
			using (GraphicsPath path = RoundedSurface.PathFor(new RectangleF(0.5f,0.5f,Width-1f,Height-1f),10f*arguments.Graphics.DpiX/96f))
			using (SolidBrush fill = new SolidBrush(BackColor))
			using (Pen border = new Pen(ThemePalette.Border(Dark)))
			{
				arguments.Graphics.FillPath(fill,path);
				arguments.Graphics.DrawPath(border,path);
			}
			arguments.Graphics.SmoothingMode = previous;
		}
	}

	internal static class WindowAppearance
	{
		// Native Windows chrome; the OS continues to own the title-bar buttons,
		// resizing and accessibility. No custom borderless window is needed.
		private const int ImmersiveDarkMode = 20;
		private const int CaptionColor = 35;
		private const int TextColor = 36;
		[DllImport("dwmapi.dll", ExactSpelling = true)]
		private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

		internal static void ApplyCaption(Form form, bool dark)
		{
			if (!form.IsHandleCreated) return;
			try
			{
				bool useDark = dark && !SystemInformation.HighContrast;
				int immersiveDarkMode = useDark ? 1 : 0;
				int captionColor = SystemInformation.HighContrast ? unchecked((int)0xFFFFFFFF) : ColorTranslator.ToWin32(ThemePalette.Window(useDark));
				int textColor = SystemInformation.HighContrast ? unchecked((int)0xFFFFFFFF) : ColorTranslator.ToWin32(ThemePalette.Text(useDark));
				// Windows 11 supports these documented DWM attributes.
				// Explicit colors also make the Dark override work when Windows is light.
				int darkResult = DwmSetWindowAttribute(form.Handle, ImmersiveDarkMode, ref immersiveDarkMode, sizeof(int));
				int captionResult = DwmSetWindowAttribute(form.Handle, CaptionColor, ref captionColor, sizeof(int));
				int textResult = DwmSetWindowAttribute(form.Handle, TextColor, ref textColor, sizeof(int));
				if (darkResult != 0 || captionResult != 0 || textResult != 0)
					Recovery.Log(string.Format(CultureInfo.InvariantCulture, "Native title-bar appearance returned HRESULTs 0x{0:X8}, 0x{1:X8}, 0x{2:X8}. The OS may retain its default frame.", darkResult, captionResult, textResult));
			}
			catch (DllNotFoundException) { }
			catch (EntryPointNotFoundException) { }
		}

		internal static void StyleComboBox(ComboBox picker, bool dark)
		{
			ThemedDropDown themed = picker as ThemedDropDown;
			if (themed != null) themed.Dark = dark;
			picker.FlatStyle = FlatStyle.Flat;
			picker.DrawMode = SystemInformation.HighContrast ? DrawMode.Normal : DrawMode.OwnerDrawFixed;
			if (!SystemInformation.HighContrast) picker.ItemHeight = picker.Font.Height+5;
			picker.DrawItem -= PaintComboItem;
			picker.DrawItem += PaintComboItem;
			picker.BackColor = ThemePalette.Input(dark);
			picker.ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : ThemePalette.Text(dark);
			picker.Invalidate();
		}

		private static void PaintComboItem(object sender, DrawItemEventArgs arguments)
		{
			ComboBox picker = (ComboBox)sender;
			if (arguments.Index < 0 || arguments.Index >= picker.Items.Count) return;
			bool selected = (arguments.State & DrawItemState.Selected) != 0;
			bool dark = picker.BackColor.GetBrightness() < 0.5f;
			Color background = selected ? ThemePalette.Selection(dark) : picker.BackColor;
			Color foreground = selected && SystemInformation.HighContrast ? SystemColors.HighlightText : picker.ForeColor;
			using (SolidBrush brush = new SolidBrush(background)) arguments.Graphics.FillRectangle(brush, arguments.Bounds);
			Rectangle textBounds = Rectangle.Inflate(arguments.Bounds, -3, 0);
			TextRenderer.DrawText(arguments.Graphics, picker.GetItemText(picker.Items[arguments.Index]), picker.Font,
				textBounds, foreground, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
				TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			arguments.DrawFocusRectangle();
		}
	}

	// The WinForms menu retains native keyboard navigation and accessibility.
	internal sealed class ThemedMenuColors : ProfessionalColorTable
	{
		private readonly Color surface, selection, border;
		internal ThemedMenuColors(bool dark)
		{
			UseSystemColors = false; surface = ThemePalette.Card(dark); selection = ThemePalette.Selection(dark); border = ThemePalette.Border(dark);
		}
		public override Color ToolStripDropDownBackground { get { return surface; } }
		public override Color ImageMarginGradientBegin { get { return surface; } }
		public override Color ImageMarginGradientMiddle { get { return surface; } }
		public override Color ImageMarginGradientEnd { get { return surface; } }
		public override Color MenuBorder { get { return border; } }
		public override Color MenuItemBorder { get { return selection; } }
		public override Color MenuItemSelected { get { return selection; } }
		public override Color MenuItemSelectedGradientBegin { get { return selection; } }
		public override Color MenuItemSelectedGradientEnd { get { return selection; } }
		public override Color SeparatorDark { get { return border; } }
		public override Color SeparatorLight { get { return surface; } }
	}

	// Paint both the drop-down surface and any residual framework-reserved margin.
	// Keep WinForms' normal item navigation, selection and accessibility behavior.
	internal sealed class ThemedMenuRenderer : ToolStripProfessionalRenderer
	{
		private readonly bool dark;
		internal ThemedMenuRenderer(bool dark) : base(new ThemedMenuColors(dark)) { this.dark=dark; RoundedEdges = false; }
		protected override void OnRenderArrow(ToolStripArrowRenderEventArgs arguments)
		{
			arguments.ArrowColor=ThemePalette.Text(dark); base.OnRenderArrow(arguments);
		}
		protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs arguments)
		{
			using (SolidBrush brush = new SolidBrush(ColorTable.ToolStripDropDownBackground))
				arguments.Graphics.FillRectangle(brush,arguments.AffectedBounds);
		}
		protected override void OnRenderImageMargin(ToolStripRenderEventArgs arguments)
		{
			using (SolidBrush brush = new SolidBrush(ColorTable.ToolStripDropDownBackground))
				arguments.Graphics.FillRectangle(brush,arguments.AffectedBounds);
		}
	}

	// Paint the themed surface once per WM_PAINT, rather than first showing
	// the native control and then drawing the custom face over it. The native
	// paint DC clips to the update region; the buffer is rendered in one pass.
	internal static class BufferedNativeFace
	{
		internal const int PaintMessage=0x000F, EraseMessage=0x0014;

		[StructLayout(LayoutKind.Sequential)]
		private struct PaintStruct
		{
			internal IntPtr DeviceContext;
			internal int Erase, Left, Top, Right, Bottom, Restore, IncrementalUpdate;
			// PAINTSTRUCT's reserved 32-byte array, inline on both x86 and x64.
			internal int Reserved0, Reserved1, Reserved2, Reserved3, Reserved4, Reserved5, Reserved6, Reserved7;
		}
		[DllImport("user32.dll")]
		private static extern IntPtr BeginPaint(IntPtr window,out PaintStruct paint);
		[DllImport("user32.dll")]
		private static extern bool EndPaint(IntPtr window,ref PaintStruct paint);

		internal static bool Paint(Control control,Action<Graphics> draw)
		{
			IntPtr window=control.Handle;
			Rectangle bounds=control.ClientRectangle;
			if(bounds.Width<2||bounds.Height<2)return false;
			PaintStruct paint;
			IntPtr deviceContext=BeginPaint(window,out paint);
			if(deviceContext==IntPtr.Zero)return false;
			try
			{
				if(paint.Right<=paint.Left||paint.Bottom<=paint.Top)return true;
				using(Graphics graphics=Graphics.FromHdc(deviceContext))
				using(BufferedGraphics buffer=BufferedGraphicsManager.Current.Allocate(graphics,bounds))
				{
					draw(buffer.Graphics);
					buffer.Render(graphics);
				}
				return true;
			}
			finally { EndPaint(window,ref paint); }
		}
	}

	// Paint only the closed face of the existing native DropDownList. The
	// actual dropdown window, keyboard navigation, mouse input and accessibility
	// remain WinForms-owned. If the optional paint fails, keep the native face.
	internal sealed class ThemedDropDown : ComboBox
	{
		internal bool Dark;
		private bool paintFailed;
		protected override void WndProc(ref Message message)
		{
			if ((message.Msg==BufferedNativeFace.PaintMessage || message.Msg==BufferedNativeFace.EraseMessage) &&
				!paintFailed && IsHandleCreated && !IsDisposed && ClientSize.Width>1 && ClientSize.Height>1 &&
				DropDownStyle==ComboBoxStyle.DropDownList && !SystemInformation.HighContrast)
			{
				if(message.Msg==BufferedNativeFace.EraseMessage)
				{
					// The buffered face paints its own complete background.
					message.Result=new IntPtr(1); return;
				}
				try
				{
					if(message.WParam==IntPtr.Zero && BufferedNativeFace.Paint(this,DrawFace))
					{
						message.Result=IntPtr.Zero; return;
					}
				}
				catch(Exception error)
				{
					paintFailed=true;
					Storage.Log("Themed dropdown painting failed; using native control: "+error.Message,LogLevel.Warning);
					Invalidate();
				}
			}
			base.WndProc(ref message);
		}
		private void DrawFace(Graphics graphics)
		{
			int width=ClientSize.Width, height=ClientSize.Height;
			if (width<2 || height<2) return;
			float scale=graphics.DpiX/96f;
			int inset=Math.Max(4,(int)Math.Round(9f*scale));
			int arrowWidth=Math.Max(16,(int)Math.Round(27f*scale));
			Color back=Enabled ? ThemePalette.Input(Dark) : ThemePalette.Card(Dark);
			Color fore=Enabled ? ForeColor : ThemePalette.Muted(Dark);
			Color border=Enabled && Focused ? ThemePalette.Accent(Dark) : ThemePalette.Border(Dark);
			using (SolidBrush background=new SolidBrush(Parent != null ? Parent.BackColor : BackColor)) graphics.FillRectangle(background,ClientRectangle);
			SmoothingMode previous=graphics.SmoothingMode; graphics.SmoothingMode=SmoothingMode.AntiAlias;
			using (GraphicsPath path=RoundedSurface.PathFor(new RectangleF(0.5f,0.5f,width-1f,height-1f),7f*scale))
			using (SolidBrush fill=new SolidBrush(back))
			using (Pen outline=new Pen(border))
			{
				graphics.FillPath(fill,path); graphics.DrawPath(outline,path);
			}
			using (GraphicsPath arrow=RoundedSurface.Triangle(width-arrowWidth/2f,height/2f,9f*scale,6f*scale,1.3f*scale,true))
			using (SolidBrush fill=new SolidBrush(ThemePalette.Muted(Dark))) graphics.FillPath(fill,arrow);
			graphics.SmoothingMode=previous;
			string text=SelectedItem==null ? Text : GetItemText(SelectedItem);
			Rectangle bounds=new Rectangle(inset,0,Math.Max(1,width-inset-arrowWidth),height);
			TextRenderer.DrawText(graphics,text,Font,bounds,fore,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
		}
		protected override void OnSelectedIndexChanged(EventArgs arguments) { base.OnSelectedIndexChanged(arguments); Invalidate(); }
		protected override void OnGotFocus(EventArgs arguments) { base.OnGotFocus(arguments); Invalidate(); }
		protected override void OnLostFocus(EventArgs arguments) { base.OnLostFocus(arguments); Invalidate(); }
		protected override void OnEnabledChanged(EventArgs arguments) { base.OnEnabledChanged(arguments); Invalidate(); }
		protected override void OnDropDown(EventArgs arguments) { base.OnDropDown(arguments); Invalidate(); }
		protected override void OnDropDownClosed(EventArgs arguments) { base.OnDropDownClosed(arguments); Invalidate(); }
	}

	// Native TrackBar interaction and accessibility remain intact. Draw a
	// softer rail and round thumb using the native geometry, not an independent
	// value-to-pixel calculation. On high contrast or paint failure use Windows.
	internal sealed class ThemedTrackBar : TrackBar
	{
		internal bool Dark;
		private bool paintFailed;
		private const int GetThumbRect=0x0400+25;
		private const int GetChannelRect=0x0400+26;

		[StructLayout(LayoutKind.Sequential)]
		private struct NativeRectangle
		{
			internal int Left,Top,Right,Bottom;
		}
		[DllImport("user32.dll",EntryPoint="SendMessageW")]
		private static extern IntPtr GetRectangle(IntPtr window,int message,IntPtr parameter,ref NativeRectangle rectangle);

		protected override void WndProc(ref Message message)
		{
			if((message.Msg==BufferedNativeFace.PaintMessage || message.Msg==BufferedNativeFace.EraseMessage) &&
				!paintFailed && IsHandleCreated && !IsDisposed && ClientSize.Width>1 && ClientSize.Height>1 &&
				Orientation==System.Windows.Forms.Orientation.Horizontal && !SystemInformation.HighContrast)
			{
				if(message.Msg==BufferedNativeFace.EraseMessage)
				{
					message.Result=new IntPtr(1); return;
				}
				try
				{
					if(message.WParam==IntPtr.Zero)
					{
						NativeRectangle thumb=new NativeRectangle(),channel=new NativeRectangle();
						GetRectangle(Handle,GetThumbRect,IntPtr.Zero,ref thumb);
						GetRectangle(Handle,GetChannelRect,IntPtr.Zero,ref channel);
						if(thumb.Right>thumb.Left && thumb.Bottom>thumb.Top && channel.Right>channel.Left &&
							BufferedNativeFace.Paint(this,delegate(Graphics graphics){DrawFace(graphics,thumb,channel);}))
						{
							message.Result=IntPtr.Zero; return;
						}
					}
				}
				catch(Exception error)
				{
					paintFailed=true;
					Storage.Log("Themed slider painting failed; using native control: "+error.Message,LogLevel.Warning);
					Invalidate();
				}
			}
			base.WndProc(ref message);
		}
		private void DrawFace(Graphics graphics,NativeRectangle thumb,NativeRectangle channel)
		{
			float scale=graphics.DpiX/96f;
			float centerX=(thumb.Left+thumb.Right)/2f,centerY=(thumb.Top+thumb.Bottom)/2f;
			float railLeft=Math.Min(channel.Left,centerX),railRight=Math.Max(channel.Right,centerX);
			float railHeight=4f*scale;
			float diameter=Math.Min(14f*scale,Math.Max(9f*scale,thumb.Right-thumb.Left+2f*scale));
			Color track=Dark ? Color.FromArgb(73,82,94) : Color.FromArgb(192,202,214);
			Color selected=Enabled ? ThemePalette.Accent(Dark) : ThemePalette.Border(Dark);
			Color knob=Enabled ? ThemePalette.Accent(Dark) : ThemePalette.Muted(Dark);
			using(SolidBrush surface=new SolidBrush(BackColor)) graphics.FillRectangle(surface,ClientRectangle);
			SmoothingMode previous=graphics.SmoothingMode;
			graphics.SmoothingMode=SmoothingMode.AntiAlias;
			using(GraphicsPath rail=RoundedSurface.PathFor(new RectangleF(railLeft,centerY-railHeight/2f,railRight-railLeft,railHeight),railHeight/2f))
			using(SolidBrush fill=new SolidBrush(track)) graphics.FillPath(fill,rail);
			if(Enabled && centerX>railLeft)
			{
				using(GraphicsPath filledRail=RoundedSurface.PathFor(new RectangleF(railLeft,centerY-railHeight/2f,centerX-railLeft,railHeight),railHeight/2f))
				using(SolidBrush fill=new SolidBrush(selected)) graphics.FillPath(fill,filledRail);
			}
			RectangleF knobBounds=new RectangleF(centerX-diameter/2f,centerY-diameter/2f,diameter,diameter);
			using(SolidBrush fill=new SolidBrush(knob)) graphics.FillEllipse(fill,knobBounds);
			if(Enabled && Focused)
			{
				knobBounds.Inflate(3f*scale,3f*scale);
				using(Pen focus=new Pen(ThemePalette.Accent(Dark),1.2f*scale)) graphics.DrawEllipse(focus,knobBounds);
			}
			graphics.SmoothingMode=previous;
		}
		protected override void OnValueChanged(EventArgs arguments) { base.OnValueChanged(arguments); Invalidate(); }
		protected override void OnGotFocus(EventArgs arguments) { base.OnGotFocus(arguments); Invalidate(); }
		protected override void OnLostFocus(EventArgs arguments) { base.OnLostFocus(arguments); Invalidate(); }
		protected override void OnEnabledChanged(EventArgs arguments) { base.OnEnabledChanged(arguments); Invalidate(); }
		protected override void OnResize(EventArgs arguments) { base.OnResize(arguments); Invalidate(); }
	}

	// The capture remains a native read-only TextBox; the surrounding panel owns
	// the rounded background and focus outline. No global keyboard capture.
	internal sealed class ThemedCaptureField : Panel
	{
		internal bool Dark;
		private readonly TextBox input;
		internal ThemedCaptureField(TextBox input)
		{
			this.input=input;
			Padding=new Padding(10,4,10,4); TabStop=false;
			SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
			input.BorderStyle=BorderStyle.None; input.Dock=DockStyle.None; input.Anchor=AnchorStyles.Top|AnchorStyles.Left;
			input.GotFocus+=delegate{Invalidate();};
			input.LostFocus+=delegate{Invalidate();};
			MouseDown+=delegate{input.Focus();};
			Controls.Add(input);
		}
		protected override void OnLayout(LayoutEventArgs arguments)
		{
			base.OnLayout(arguments);
			if(input==null)return;
			Rectangle inner=DisplayRectangle;
			int height=input.PreferredHeight;
			Rectangle bounds=new Rectangle(inner.Left,inner.Top+Math.Max(0,(inner.Height-height)/2),Math.Max(1,inner.Width),height);
			if(input.Bounds!=bounds)input.Bounds=bounds;
		}
		protected override void OnPaintBackground(PaintEventArgs arguments)
		{
			if(ClientSize.Width<2||ClientSize.Height<2){base.OnPaintBackground(arguments);return;}
			float scale=arguments.Graphics.DpiX/96f;
			Color back=ThemePalette.Input(Dark);
			Color border=input!=null&&input.Focused ? ThemePalette.Accent(Dark) : ThemePalette.Border(Dark);
			arguments.Graphics.Clear(Parent!=null?Parent.BackColor:BackColor);
			if(SystemInformation.HighContrast)
			{
				using(SolidBrush fill=new SolidBrush(back))arguments.Graphics.FillRectangle(fill,ClientRectangle);
				using(Pen outline=new Pen(border))arguments.Graphics.DrawRectangle(outline,0,0,Width-1,Height-1);
				return;
			}
			SmoothingMode previous=arguments.Graphics.SmoothingMode;
			arguments.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
			using(GraphicsPath path=RoundedSurface.PathFor(new RectangleF(0.5f,0.5f,Width-1f,Height-1f),7f*scale))
			using(SolidBrush fill=new SolidBrush(back))
			using(Pen outline=new Pen(border))
			{
				arguments.Graphics.FillPath(fill,path);arguments.Graphics.DrawPath(outline,path);
			}
			arguments.Graphics.SmoothingMode=previous;
		}
	}

	// Standard CheckBox state, mouse, keyboard and accessibility with a themed
	// glyph. This is separate from the application-wide On/Off switch.
	internal sealed class ThemedCheckBox : CheckBox
	{
		internal bool Dark;
		private bool pointerInside;
		internal ThemedCheckBox()
		{
			AutoSize=false; Height=30; Margin=new Padding(3,5,3,3);
			FlatStyle=FlatStyle.Flat; UseVisualStyleBackColor=false;
			SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
		}
		protected override void OnPaint(PaintEventArgs arguments)
		{
			if(SystemInformation.HighContrast){base.OnPaint(arguments);return;}
			if(ClientSize.Width<2||ClientSize.Height<2)return;
			float scale=arguments.Graphics.DpiX/96f, size=16f*scale;
			float top=(Height-size)/2f;
			RectangleF glyph=new RectangleF(1f*scale,top,size,size);
			Color parent=Parent!=null?Parent.BackColor:BackColor;
			Color text=Enabled?ThemePalette.Text(Dark):ThemePalette.Muted(Dark);
			Color back=Checked&&Enabled?ThemePalette.Accent(Dark):ThemePalette.Input(Dark);
			Color border=!Enabled?ThemePalette.Border(Dark):Checked||pointerInside?ThemePalette.Accent(Dark):Dark?Color.FromArgb(109,120,133):Color.FromArgb(158,174,191);
			using(SolidBrush surface=new SolidBrush(parent))arguments.Graphics.FillRectangle(surface,ClientRectangle);
			SmoothingMode previous=arguments.Graphics.SmoothingMode;
			arguments.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
			using(GraphicsPath path=RoundedSurface.PathFor(glyph,4f*scale))
			using(SolidBrush fill=new SolidBrush(back))
			using(Pen outline=new Pen(border))
			{
				arguments.Graphics.FillPath(fill,path);arguments.Graphics.DrawPath(outline,path);
			}
			if(Checked)
			{
				Color check=Enabled?(Dark?Color.FromArgb(19,31,43):Color.White):ThemePalette.Muted(Dark);
				using(Pen stroke=new Pen(check,1.8f*scale))
				{
					stroke.StartCap=stroke.EndCap=LineCap.Round;stroke.LineJoin=LineJoin.Round;
					arguments.Graphics.DrawLines(stroke,new[]{
						new PointF(glyph.Left+size*0.23f,glyph.Top+size*0.51f),
						new PointF(glyph.Left+size*0.43f,glyph.Top+size*0.71f),
						new PointF(glyph.Left+size*0.79f,glyph.Top+size*0.30f)});
				}
			}
			arguments.Graphics.SmoothingMode=previous;
			int textLeft=(int)Math.Ceiling(glyph.Right+6f*scale);
			TextRenderer.DrawText(arguments.Graphics,Text,Font,new Rectangle(textLeft,0,Math.Max(1,Width-textLeft),Height),text,
				TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
			if(Focused&&ShowFocusCues&&Enabled)
				ControlPaint.DrawFocusRectangle(arguments.Graphics,Rectangle.Inflate(ClientRectangle,-1,-1),text,parent);
		}
		protected override void OnCheckedChanged(EventArgs arguments){base.OnCheckedChanged(arguments);Invalidate();}
		protected override void OnMouseEnter(EventArgs arguments){base.OnMouseEnter(arguments);pointerInside=true;Invalidate();}
		protected override void OnMouseLeave(EventArgs arguments){base.OnMouseLeave(arguments);pointerInside=false;Invalidate();}
		protected override void OnGotFocus(EventArgs arguments){base.OnGotFocus(arguments);Invalidate();}
		protected override void OnLostFocus(EventArgs arguments){base.OnLostFocus(arguments);Invalidate();}
		protected override void OnEnabledChanged(EventArgs arguments){base.OnEnabledChanged(arguments);Invalidate();}
	}

	// A real native CheckBox keeps its checked accessibility state and keyboard
	// activation. AutoCheck is off: the shared configuration is authoritative.
	internal sealed class ThemedSwitch : CheckBox
	{
		internal bool Dark;
		private bool pointerInside;
		internal ThemedSwitch()
		{
			AutoCheck=false; AutoSize=false; Width=100; Height=36; Margin=new Padding(3,2,3,2);
			AccessibleName="Preset hotkeys";
			AccessibleDescription="Enable or disable preset hotkeys. The optional toggle shortcut remains available.";
			SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
		}
		protected override void OnPaint(PaintEventArgs arguments)
		{
			if (SystemInformation.HighContrast) { base.OnPaint(arguments); return; }
			if (ClientSize.Width<2 || ClientSize.Height<2) return;
			float scale=arguments.Graphics.DpiX/96f;
			float trackWidth=46f*scale, trackHeight=22f*scale;
			float trackLeft=4f*scale, trackTop=(Height-trackHeight)/2f;
			Color parent=Parent!=null ? Parent.BackColor : BackColor;
			Color foreground=Enabled ? ThemePalette.Text(Dark) : ThemePalette.Muted(Dark);
			Color track=Checked && Enabled ? ThemePalette.Accent(Dark) : Dark ? Color.FromArgb(68,76,87) : Color.FromArgb(205,214,224);
			Color knob=Checked && Enabled && Dark ? Color.FromArgb(27,39,51) : Dark ? Color.FromArgb(231,237,243) : Color.White;
			Color outline=pointerInside && Enabled ? ThemePalette.Accent(Dark) : Checked && Enabled ? track : Dark ? Color.FromArgb(109,120,133) : Color.FromArgb(158,174,191);
			using (SolidBrush fill=new SolidBrush(parent)) arguments.Graphics.FillRectangle(fill,ClientRectangle);
			SmoothingMode previous=arguments.Graphics.SmoothingMode; arguments.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
			using (GraphicsPath path=RoundedSurface.PathFor(new RectangleF(trackLeft,trackTop,trackWidth,trackHeight),trackHeight/2f))
			using (SolidBrush fill=new SolidBrush(track))
			using (Pen border=new Pen(outline))
			{
				arguments.Graphics.FillPath(fill,path); arguments.Graphics.DrawPath(border,path);
			}
			float knobSize=14f*scale, knobLeft=Checked ? trackLeft+trackWidth-knobSize-4f*scale : trackLeft+4f*scale;
			using (SolidBrush fill=new SolidBrush(knob)) arguments.Graphics.FillEllipse(fill,knobLeft,trackTop+(trackHeight-knobSize)/2f,knobSize,knobSize);
			arguments.Graphics.SmoothingMode=previous;
			int textLeft=(int)Math.Ceiling(trackLeft+trackWidth+7f*scale);
			Rectangle textBounds=new Rectangle(textLeft,0,Math.Max(1,Width-textLeft),Height);
			TextRenderer.DrawText(arguments.Graphics,Text,Font,textBounds,foreground,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
			if (Focused && ShowFocusCues && Enabled)
				ControlPaint.DrawFocusRectangle(arguments.Graphics,Rectangle.Inflate(ClientRectangle,-2,-2),foreground,parent);
		}
		protected override void OnCheckedChanged(EventArgs arguments) { base.OnCheckedChanged(arguments); Invalidate(); }
		protected override void OnMouseEnter(EventArgs arguments) { base.OnMouseEnter(arguments); pointerInside=true; Invalidate(); }
		protected override void OnMouseLeave(EventArgs arguments) { base.OnMouseLeave(arguments); pointerInside=false; Invalidate(); }
		protected override void OnGotFocus(EventArgs arguments) { base.OnGotFocus(arguments); Invalidate(); }
		protected override void OnLostFocus(EventArgs arguments) { base.OnLostFocus(arguments); Invalidate(); }
		protected override void OnEnabledChanged(EventArgs arguments) { base.OnEnabledChanged(arguments); Invalidate(); }
	}

	internal sealed class ThemedButton : Button
	{
		private bool pointerInside, pressed, primary;
		internal bool Dark;
		internal int TriangleDirection; // -1 up, +1 down; zero uses normal text.
		internal bool GearIcon;
		internal bool Primary { get { return primary; } set { if (primary != value) { primary = value; Invalidate(); } } }

		internal ThemedButton()
		{
			FlatStyle = FlatStyle.Flat;
			Height = 34;
			Margin = new Padding(3,2,3,2);
			UseVisualStyleBackColor = false;
			SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
		}

		protected override void OnPaint(PaintEventArgs arguments)
		{
			if (SystemInformation.HighContrast)
			{
				base.OnPaint(arguments);
				return;
			}
			if (ClientSize.Width < 2 || ClientSize.Height < 2) return;
			Color background, border, foreground;
			if (Enabled && primary)
			{
				background = Dark
					? (pressed ? Color.FromArgb(105,161,210) : pointerInside ? Color.FromArgb(154,203,242) : ThemePalette.Accent(true))
					: (pressed ? Color.FromArgb(24,76,135) : pointerInside ? Color.FromArgb(44,115,187) : ThemePalette.Accent(false));
				border = background;
				foreground = Dark ? Color.FromArgb(19,31,43) : Color.White;
			}
			else if (Dark)
			{
				background = !Enabled ? Color.FromArgb(42,46,51) : pressed ? Color.FromArgb(59,73,88) :
					pointerInside ? Color.FromArgb(58,65,74) : Color.FromArgb(47,53,61);
				border = !Enabled ? ThemePalette.Border(true) : Color.FromArgb(73,82,94);
				foreground = Enabled ? ThemePalette.Text(true) : Color.FromArgb(134,145,159);
			}
			else
			{
				background = !Enabled ? Color.FromArgb(239,242,246) : pressed ? Color.FromArgb(216,232,248) :
					pointerInside ? Color.FromArgb(237,244,251) : Color.White;
				border = Enabled ? Color.FromArgb(192,204,217) : ThemePalette.Border(false);
				foreground = Enabled ? ThemePalette.Text(false) : Color.FromArgb(109,120,133);
			}
			// Clear the tiny corner areas to the parent surface before painting.
			using (SolidBrush parent = new SolidBrush(Parent != null ? Parent.BackColor : BackColor)) arguments.Graphics.FillRectangle(parent,ClientRectangle);
			SmoothingMode previous = arguments.Graphics.SmoothingMode;
			arguments.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
			using (GraphicsPath path = RoundedSurface.PathFor(new RectangleF(0.5f,0.5f,Width-1f,Height-1f),6f*arguments.Graphics.DpiX/96f))
			using (SolidBrush fill = new SolidBrush(background))
			using (Pen outline = new Pen(border))
			{
				arguments.Graphics.FillPath(fill,path);
				arguments.Graphics.DrawPath(outline,path);
			}
			if (GearIcon)
			{
				float scale=arguments.Graphics.DpiX/96f;
				float centerX=ClientSize.Width/2f,centerY=ClientSize.Height/2f;
				float outer=9f*scale,root=6.9f*scale;
				// Eight evenly spaced teeth; the entire outline and circular
				// hub share the actual client rectangle's centre, not font metrics.
				List<PointF> points=new List<PointF>();
				for(int tooth=0;tooth<8;tooth++)
				{
					double centerAngle=tooth*Math.PI/4.0-Math.PI/2.0;
					float[] radii={root,outer,outer,root};
					double[] offsets={-Math.PI/8.0,-Math.PI/17.0,Math.PI/17.0,Math.PI/8.0};
					for(int index=0;index<4;index++)
					{
						double angle=centerAngle+offsets[index];
						points.Add(new PointF(centerX+(float)Math.Cos(angle)*radii[index],centerY+(float)Math.Sin(angle)*radii[index]));
					}
				}
				using(Pen stroke=new Pen(foreground,1.35f*scale))
				{
					stroke.LineJoin=LineJoin.Round;
					arguments.Graphics.DrawPolygon(stroke,points.ToArray());
					float hub=3.1f*scale;
					arguments.Graphics.DrawEllipse(stroke,centerX-hub,centerY-hub,hub*2f,hub*2f);
				}
			}
			else if (TriangleDirection != 0)
			{
				float scale=arguments.Graphics.DpiX/96f;
				using (GraphicsPath triangle=RoundedSurface.Triangle(Width/2f,Height/2f,14f*scale,12f*scale,1.8f*scale,TriangleDirection>0))
				using (SolidBrush fill=new SolidBrush(foreground)) arguments.Graphics.FillPath(fill,triangle);
			}
			arguments.Graphics.SmoothingMode = previous;
			if (!GearIcon && TriangleDirection == 0)
			{
				Rectangle bounds = Rectangle.Inflate(ClientRectangle, -5, -2);
				TextRenderer.DrawText(arguments.Graphics, Text, Font, bounds, foreground,
					TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
					TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			}
			if (Focused && ShowFocusCues && Enabled)
			{
				Rectangle focus = Rectangle.Inflate(ClientRectangle, -3, -3);
				if (focus.Width > 0 && focus.Height > 0) ControlPaint.DrawFocusRectangle(arguments.Graphics, focus, foreground, background);
			}
		}

		protected override void OnMouseEnter(EventArgs arguments) { base.OnMouseEnter(arguments); pointerInside = true; Invalidate(); }
		protected override void OnMouseLeave(EventArgs arguments) { base.OnMouseLeave(arguments); pointerInside = false; pressed = false; Invalidate(); }
		protected override void OnMouseDown(MouseEventArgs arguments) { base.OnMouseDown(arguments); pressed = arguments.Button == MouseButtons.Left; Invalidate(); }
		protected override void OnMouseUp(MouseEventArgs arguments) { base.OnMouseUp(arguments); pressed = false; Invalidate(); }
		protected override void OnKeyDown(KeyEventArgs arguments) { base.OnKeyDown(arguments); if (arguments.KeyCode == Keys.Space) { pressed = true; Invalidate(); } }
		protected override void OnKeyUp(KeyEventArgs arguments) { base.OnKeyUp(arguments); pressed = false; Invalidate(); }
		protected override void OnGotFocus(EventArgs arguments) { base.OnGotFocus(arguments); Invalidate(); }
		protected override void OnLostFocus(EventArgs arguments) { base.OnLostFocus(arguments); pressed = false; Invalidate(); }
		protected override void OnEnabledChanged(EventArgs arguments) { base.OnEnabledChanged(arguments); pressed = false; Invalidate(); }
	}

}

// The settings window and small questions, in the same glass as the boxes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DesktopBoxes
{
    // A normal window that looks like a box: glass, round corners, a coloured stripe and a close button.
    public class GlassWindow : Window
    {
        protected readonly Config Set; readonly Border frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14) }, tint = new Border { CornerRadius = new CornerRadius(13) }, grain = new Border { CornerRadius = new CornerRadius(13) };
        protected readonly Grid Body = new Grid();

        public GlassWindow(Config set, string title)
        {
            Set = set; Title = title; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.CanMinimize; WindowStartupLocation = WindowStartupLocation.CenterScreen; FontSize = 13;
            Resources = Look.Styles(); Resources.MergedDictionaries.Add(Styles());
            var root = new DockPanel(); frame.Child = tint; tint.Child = grain; grain.Child = root; Content = frame;
            var head = new DockPanel { Background = Brushes.Transparent, Height = 46, LastChildFill = true }; DockPanel.SetDock(head, Dock.Top); root.Children.Add(head); root.Children.Add(Body);
            var stripe = new Border { Width = 4, Height = 17, CornerRadius = new CornerRadius(2), Margin = new Thickness(18, 0, 9, 0) }; stripe.SetResourceReference(Border.BackgroundProperty, "Accent"); head.Children.Add(stripe);
            var x = new Button { Content = "\uE8BB", FontSize = 10, Width = 32, Height = 30, Margin = new Thickness(0, 0, 9, 0), Style = (Style)Resources["Glyph"], ToolTip = "Close", IsCancel = true }; AutomationProperties.SetName(x, "Close"); x.Click += delegate { Close(); }; DockPanel.SetDock(x, Dock.Right); head.Children.Add(x);
            head.Children.Add(Ui.Text(title, 15, "Text", FontWeights.SemiBold)); head.MouseLeftButtonDown += delegate { DragMove(); };
            LocationChanged += delegate { Aim(); }; SizeChanged += delegate { Aim(); };
            SourceInitialized += delegate { var h = new WindowInteropHelper(this).Handle; Glass.Watch(h); Closed += delegate { Glass.Unwatch(h); }; };
            if (Spring.Enabled) { Opacity = 0; Loaded += delegate { BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160))); }; }
            Dress();
        }

        public void Aim() { if (Theme.Get(Set.Theme).Glass) Look.AimGlass(frame, this); }
        public virtual void Dress()
        {
            var t = Theme.Get(Set.Theme); Look.Fill(Resources, Set); FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            tint.Background = t.Glass ? Look.B(t.Back, 0.62) : null; grain.Background = t.Glass ? Glass.Grain : null; // darker than a box, there is more to read
            if (t.Glass) Aim(); else frame.Background = Look.B(t.Back, 0.98); frame.BorderBrush = t.Glass ? Look.FrostEdge() : Look.B(t.Muted, 0.3);
        }

        protected Button Btn(string text, string style, Action act) { var b = new Button { Content = text, Style = (Style)Resources[style] }; b.Click += delegate { act(); }; return b; }

        // Buttons, switches and fields like in Photon and Lumen.
        static ResourceDictionary Styles()
        {
            return (ResourceDictionary)XamlReader.Parse(@"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Focus'><Setter Property='Control.Template'><Setter.Value><ControlTemplate><Rectangle Margin='-3' RadiusX='13' RadiusY='13' Stroke='{DynamicResource Accent}' StrokeThickness='2'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Btn' TargetType='Button'>
    <Setter Property='Background' Value='{DynamicResource Panel}'/><Setter Property='Foreground' Value='{DynamicResource Text}'/><Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
    <Setter Property='FontWeight' Value='SemiBold'/><Setter Property='MinHeight' Value='36'/><Setter Property='Padding' Value='16,0'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Grid x:Name='g' RenderTransformOrigin='.5,.5'><Grid.RenderTransform><ScaleTransform x:Name='s'/></Grid.RenderTransform>
        <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='12'/>
        <Border x:Name='h' Background='#FFFFFF' Opacity='0' CornerRadius='12'/>
        <ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName='h' Storyboard.TargetProperty='Opacity' To='.1' Duration='0:0:.12'/></Storyboard></BeginStoryboard></Trigger.EnterActions>
          <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName='h' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:.15'/></Storyboard></BeginStoryboard></Trigger.ExitActions></Trigger>
        <Trigger Property='IsPressed' Value='True'><Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName='s' Storyboard.TargetProperty='ScaleX' To='.95' Duration='0:0:.08'/><DoubleAnimation Storyboard.TargetName='s' Storyboard.TargetProperty='ScaleY' To='.95' Duration='0:0:.08'/></Storyboard></BeginStoryboard></Trigger.EnterActions>
          <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName='s' Storyboard.TargetProperty='ScaleX' To='1' Duration='0:0:.12'/><DoubleAnimation Storyboard.TargetName='s' Storyboard.TargetProperty='ScaleY' To='1' Duration='0:0:.12'/></Storyboard></BeginStoryboard></Trigger.ExitActions></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter TargetName='g' Property='Opacity' Value='.4'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Main' TargetType='Button' BasedOn='{StaticResource Btn}'><Setter Property='Background' Value='{DynamicResource Accent}'/><Setter Property='Foreground' Value='{DynamicResource OnAccent}'/><Setter Property='BorderBrush' Value='Transparent'/></Style>
  <Style x:Key='Bad' TargetType='Button' BasedOn='{StaticResource Btn}'><Setter Property='Background' Value='#FF6B6B'/><Setter Property='Foreground' Value='#1C0505'/><Setter Property='BorderBrush' Value='Transparent'/></Style>
  <Style x:Key='Nav' TargetType='RadioButton'><Setter Property='Foreground' Value='{DynamicResource Muted}'/><Setter Property='Height' Value='40'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Border x:Name='b' Background='Transparent' CornerRadius='12' Padding='12,0'><StackPanel Orientation='Horizontal'>
      <TextBlock x:Name='i' Text='{TemplateBinding Tag}' FontFamily='Segoe MDL2 Assets' FontWeight='Normal' FontSize='14' Width='26' VerticalAlignment='Center'/><ContentPresenter VerticalAlignment='Center'/></StackPanel></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Hover}'/><Setter Property='Foreground' Value='{DynamicResource Text}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='{DynamicResource Text}'/><Setter TargetName='i' Property='Foreground' Value='{DynamicResource Accent}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Chip' TargetType='RadioButton'><Setter Property='Foreground' Value='{DynamicResource Text}'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='FontSize' Value='12.5'/><Setter Property='Margin' Value='0,0,8,8'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Border x:Name='b' Background='{DynamicResource Panel}' BorderBrush='{DynamicResource Line}' BorderThickness='1' CornerRadius='11' Padding='13,7,13,8'><ContentPresenter/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Accent}'/><Setter TargetName='b' Property='BorderBrush' Value='Transparent'/><Setter Property='Foreground' Value='{DynamicResource OnAccent}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Pick' TargetType='RadioButton'><Setter Property='Foreground' Value='{DynamicResource Text}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Border x:Name='b' Background='Transparent' BorderBrush='Transparent' BorderThickness='1' CornerRadius='11' Padding='10,7'><ContentPresenter/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Glow}'/><Setter TargetName='b' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Dot' TargetType='RadioButton'><Setter Property='Cursor' Value='Hand'/><Setter Property='Margin' Value='0,0,0,5'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'>
      <Grid Width='28' Height='28' Background='Transparent'><Ellipse x:Name='o' Stroke='{DynamicResource Text}' StrokeThickness='2' Opacity='0'/><Ellipse Margin='5' Fill='{TemplateBinding Background}'/></Grid>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='o' Property='Opacity' Value='.4'/></Trigger><Trigger Property='IsChecked' Value='True'><Setter TargetName='o' Property='Opacity' Value='1'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Switch' TargetType='CheckBox'><Setter Property='Foreground' Value='{DynamicResource Text}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
      <Border x:Name='r' Background='Transparent' CornerRadius='12' Padding='12,9'><DockPanel>
        <Grid DockPanel.Dock='Right' Width='42' Height='25' Margin='16,0,0,0' VerticalAlignment='Center'><Border Background='{DynamicResource Track}' CornerRadius='12.5'/><Border x:Name='on' Background='{DynamicResource Accent}' CornerRadius='12.5' Opacity='0'/>
          <Ellipse Width='19' Height='19' Fill='White' HorizontalAlignment='Left' Margin='3,0'><Ellipse.RenderTransform><TranslateTransform x:Name='t'/></Ellipse.RenderTransform></Ellipse></Grid>
        <ContentPresenter VerticalAlignment='Center'/></DockPanel></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='r' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName='t' Storyboard.TargetProperty='X' To='17' Duration='0:0:.18'><DoubleAnimation.EasingFunction><CubicEase/></DoubleAnimation.EasingFunction></DoubleAnimation><DoubleAnimation Storyboard.TargetName='on' Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:.18'/></Storyboard></BeginStoryboard></Trigger.EnterActions>
          <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName='t' Storyboard.TargetProperty='X' To='0' Duration='0:0:.18'><DoubleAnimation.EasingFunction><CubicEase/></DoubleAnimation.EasingFunction></DoubleAnimation><DoubleAnimation Storyboard.TargetName='on' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:.18'/></Storyboard></BeginStoryboard></Trigger.ExitActions></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Field' TargetType='TextBox'><Setter Property='Foreground' Value='{DynamicResource Text}'/><Setter Property='CaretBrush' Value='{DynamicResource Text}'/><Setter Property='SelectionBrush' Value='{DynamicResource Accent}'/><Setter Property='Padding' Value='10,8'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border x:Name='b' Background='{DynamicResource Panel}' BorderBrush='{DynamicResource Line}' BorderThickness='1' CornerRadius='11'><ScrollViewer x:Name='PART_ContentHost'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Clear' TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'><Border Height='5' CornerRadius='2.5' Background='{TemplateBinding Background}'/></Border></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Slide' TargetType='Slider'><Setter Property='Height' Value='26'/><Setter Property='IsMoveToPointEnabled' Value='True'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'><Grid Background='Transparent'>
      <Track x:Name='PART_Track'><Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource Clear}' Background='{DynamicResource Accent}' Command='Slider.DecreaseLarge'/></Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource Clear}' Background='{DynamicResource Track}' Command='Slider.IncreaseLarge'/></Track.IncreaseRepeatButton>
        <Track.Thumb><Thumb Cursor='Hand'><Thumb.Template><ControlTemplate TargetType='Thumb'><Ellipse Width='18' Height='18' Fill='White' Stroke='#40000000'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Grid></ControlTemplate></Setter.Value></Setter></Style>
</ResourceDictionary>");
        }
    }

    // One question or one line of text.
    public class Prompt : GlassWindow
    {
        public static Config Look = new Config(); // the theme to use
        public readonly TextBox Field; public readonly Button Yes, No;
        public Prompt(string title, string text, string value, string yes, bool danger) : base(Look, title)
        {
            Width = 400; SizeToContent = SizeToContent.Height; Topmost = true; ShowInTaskbar = false;
            var p = new StackPanel { Margin = new Thickness(18, 2, 18, 18) }; Body.Children.Add(p); if (text != "") { var t = Ui.Text(text, 13, "Muted", FontWeights.Normal, true); t.Margin = new Thickness(0, 0, 0, 14); p.Children.Add(t); }
            if (value != null)
            {
                Field = new TextBox { Text = value, Style = (System.Windows.Style)Resources["Field"], Margin = new Thickness(0, 0, 0, 14) }; AutomationProperties.SetName(Field, title); p.Children.Add(Field);
                Loaded += delegate { Activate(); Field.Focus(); int dot = value.LastIndexOf('.'); Field.Select(0, dot > 0 ? dot : value.Length); };
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; p.Children.Add(row);
            No = Btn("Cancel", "Btn", Close); No.IsCancel = true; Yes = Btn(yes, danger ? "Bad" : "Main", delegate { DialogResult = true; }); Yes.IsDefault = true; Yes.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(No); row.Children.Add(Yes);
        }
        public static string Ask(string title, string value) { var w = new Prompt(title, "", value, "OK", false); return w.ShowDialog() == true ? w.Field.Text : null; }
        public static bool Sure(string title, string text, string yes) { return new Prompt(title, text, null, yes, true).ShowDialog() == true; }
    }

    public class SettingsWindow : GlassWindow
    {
        readonly Manager mgr; readonly StackPanel nav = new StackPanel(); readonly TranslateTransform glide = new TranslateTransform(); readonly ScrollViewer view = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        readonly DispatcherTimer later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; readonly List<Func<UIElement>> pages = new List<Func<UIElement>>(); int page; BoxConfig chosen; static readonly string[] colors = { "#38BDF8", "#3F8CFF", "#818CF8", "#A78BFA", "#F472B6", "#FF6B6B", "#FB923C", "#FBBF24", "#34D399", "#2DD4BF", "#94A3B8", "#FFFFFF" };

        public SettingsWindow(Manager m) : base(m.Config, "Settings")
        {
            mgr = m; Width = 780; Height = 540; chosen = Set.Boxes[0]; later.Tick += delegate { later.Stop(); mgr.Refresh(); mgr.Save(); };
            Body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(188) }); Body.ColumnDefinitions.Add(new ColumnDefinition());
            var side = new Grid { Margin = new Thickness(12, 4, 8, 12) }; var ghost = new Border { Height = 40, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top, RenderTransform = glide }; ghost.SetResourceReference(Border.BackgroundProperty, "Glow"); side.Children.Add(ghost); side.Children.Add(nav); Body.Children.Add(side);
            Add("\uE8A9", "Boxes", BoxPage); Add("\uE790", "Look", LookPage); Add("\uE916", "Tasks and focus", FocusPage); Add("\uE9D9", "Screen time", TimePage); Add("\uE713", "Windows", WindowsPage);
            var wrap = new Border { Background = Brushes.Transparent, Child = view, Margin = new Thickness(6, 4, 8, 12) }; new SmoothScroll(wrap); Grid.SetColumn(wrap, 1); Body.Children.Add(wrap); ((RadioButton)nav.Children[0]).IsChecked = true;
            Closed += delegate { later.Stop(); mgr.Refresh(); mgr.Save(); };
        }
        void Add(string glyph, string name, Func<UIElement> make)
        {
            int n = pages.Count; pages.Add(make); var r = new RadioButton { Content = name, Tag = glyph, Style = (Style)Resources["Nav"], GroupName = "nav", Margin = new Thickness(0, 0, 0, 2) }; r.Checked += delegate { Go(n); }; nav.Children.Add(r);
        }
        public void Open(int n) { ((RadioButton)nav.Children[n]).IsChecked = true; }
        void Go(int n)
        {
            page = n; Show2(); if (!Spring.Enabled) { glide.Y = n * 42; return; }
            glide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(n * 42, TimeSpan.FromMilliseconds(230)) { EasingFunction = new CubicEase() });
            var move = new TranslateTransform(); view.RenderTransform = move; move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase() }); view.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }
        void Show2() { if (page < pages.Count && mgr != null) { view.Content = pages[page](); } }
        public void Reload() { if (!Set.Boxes.Contains(chosen)) chosen = Set.Boxes[0]; Show2(); }

        // parts of a page
        StackPanel Page() { return new StackPanel { Margin = new Thickness(6, 0, 14, 4) }; }
        void Head(Panel p, string s, string more = null)
        {
            var t = Ui.Text(s, 13.5, "Text", FontWeights.SemiBold); t.Margin = new Thickness(0, p.Children.Count == 0 ? 6 : 20, 0, more == null ? 10 : 2); p.Children.Add(t); if (more != null) { var u = Ui.Text(more, 12, "Muted", FontWeights.Normal, true); u.Margin = new Thickness(0, 0, 0, 10); p.Children.Add(u); }
        }
        TextBlock Label(string s) { var t = Ui.Text(s, 12, "Muted", FontWeights.Normal, true); t.Margin = new Thickness(1, 13, 0, 5); return t; }
        Border Card(params UIElement[] inside) { var s = new StackPanel(); foreach (var u in inside) s.Children.Add(u); var b = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(4), Child = s }; b.SetResourceReference(Border.BackgroundProperty, "Panel"); b.SetResourceReference(Border.BorderBrushProperty, "Line"); return b; }
        CheckBox Switch(string s, string more, bool on, Action<bool> act)
        {
            var t = new StackPanel(); t.Children.Add(Ui.Text(s, 13, "Text", FontWeights.Normal, true)); if (more != null) { var u = Ui.Text(more, 11.5, "Muted", FontWeights.Normal, true); u.Margin = new Thickness(0, 2, 0, 0); t.Children.Add(u); }
            var c = new CheckBox { Content = t, IsChecked = on, Style = (Style)Resources["Switch"] }; AutomationProperties.SetName(c, s); c.Click += delegate { act(c.IsChecked == true); mgr.Save(); }; return c;
        }
        WrapPanel Chips<T>(string group, IEnumerable<T> all, Func<T, string> name, T now, Action<T> act)
        { var w = new WrapPanel(); foreach (var x in all) { var v = x; var r = new RadioButton { Content = name(v), GroupName = group, IsChecked = Equals(v, now), Style = (Style)Resources["Chip"] }; r.Checked += delegate { act(v); mgr.Save(); }; w.Children.Add(r); } return w; }

        UIElement BoxPage()
        {
            var g = new Grid { Margin = new Thickness(6, 6, 14, 4) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new StackPanel(); g.Children.Add(left); foreach (var x in Set.Boxes)
            {
                var b = x; var line = new DockPanel(); var dot = new Border { Width = 4, Height = 16, CornerRadius = new CornerRadius(2), Background = Look.B(b.Color), Margin = new Thickness(0, 0, 9, 0) }; line.Children.Add(dot); var kind = Ui.Text(b.Kind == "" ? "" : Manager.Glyphs[b.Kind], 12, "Muted", FontWeights.Normal); kind.FontFamily = new FontFamily("Segoe MDL2 Assets"); DockPanel.SetDock(kind, Dock.Right); line.Children.Add(kind); line.Children.Add(Ui.Text(b.Title, 13, "Text", FontWeights.Normal));
                var r = new RadioButton { Content = line, GroupName = "boxes", IsChecked = b == chosen, Style = (Style)Resources["Pick"], Margin = new Thickness(0, 0, 0, 2) }; AutomationProperties.SetName(r, b.Title); r.Checked += delegate { chosen = b; Show2(); }; left.Children.Add(r);
            }
            Button add = null; add = Btn("Add a box", "Main", delegate { var m = new ContextMenu { Resources = Resources, PlacementTarget = add, Placement = PlacementMode.Bottom, VerticalOffset = 5 }; foreach (var k in Manager.Kinds) { string kind = k.Key; m.Items.Add(Ui.Item(k.Value, delegate { chosen = mgr.AddBox(kind); Show2(); })); } m.IsOpen = true; }); add.Margin = new Thickness(0, 10, 0, 0); left.Children.Add(add);

            var c = chosen; var p = new StackPanel { Margin = new Thickness(20, 0, 0, 0) }; Grid.SetColumn(p, 1); g.Children.Add(p);
            var l1 = Label("Name"); l1.Margin = new Thickness(1, 2, 0, 5); p.Children.Add(l1); var name = new TextBox { Text = c.Title, Style = (Style)Resources["Field"] }; AutomationProperties.SetName(name, "Name"); p.Children.Add(name);
            name.TextChanged += delegate { c.Title = name.Text.Trim() == "" ? "Box" : name.Text.Trim(); mgr.ApplyLook(); var row = (DockPanel)((RadioButton)left.Children[Set.Boxes.IndexOf(c)]).Content; ((TextBlock)row.Children[2]).Text = c.Title; Later(); };
            if (c.Kind == "")
            {
                p.Children.Add(Label("File types, for example: pdf, docx")); var types = new TextBox { Text = c.Types, Style = (Style)Resources["Field"], TextWrapping = TextWrapping.Wrap, MaxHeight = 96, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; AutomationProperties.SetName(types, "File types"); types.TextChanged += delegate { c.Types = types.Text; Later(); }; p.Children.Add(types);
                var h = Ui.Text("Write folder for folders and * for everything that has no other box. If two boxes have the same type, the first one gets it.", 11.5, "Muted", FontWeights.Normal, true); h.Margin = new Thickness(1, 5, 0, 0); p.Children.Add(h);
            }
            p.Children.Add(Label("Colour")); var hex = new TextBox { Text = c.Color.ToUpperInvariant(), Style = (Style)Resources["Field"], Width = 110, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) }; AutomationProperties.SetName(hex, "Colour code"); var dots = new WrapPanel(); bool busy = false;
            Action<string> paint = delegate(string v) { c.Color = v; mgr.ApplyLook(); ((Border)((DockPanel)((RadioButton)left.Children[Set.Boxes.IndexOf(c)]).Content).Children[0]).Background = Look.B(v); Later(); };
            foreach (string x in colors) { string v = x; var d = new RadioButton { Background = Look.B(v), GroupName = "color", IsChecked = Config.Same(v, c.Color), Style = (Style)Resources["Dot"] }; AutomationProperties.SetName(d, v); d.Checked += delegate { if (busy) return; busy = true; hex.Text = v; busy = false; paint(v); }; dots.Children.Add(d); }
            hex.TextChanged += delegate { if (busy || !System.Text.RegularExpressions.Regex.IsMatch(hex.Text.Trim(), "^#[0-9a-fA-F]{6}$")) return; busy = true; foreach (RadioButton d in dots.Children) d.IsChecked = Config.Same(AutomationProperties.GetName(d), hex.Text.Trim()); busy = false; paint(hex.Text.Trim()); }; p.Children.Add(dots); p.Children.Add(hex);
            var rem = Btn("Remove this box", "Btn", delegate { if (!Prompt.Sure("Remove \"" + c.Title + "\"?", c.Kind == "" ? "Your files are not touched. They will appear in another box." : "What is saved in it stays, and is back when you add the box again.", "Remove")) return; mgr.RemoveBox(c); chosen = Set.Boxes[0]; Show2(); });
            rem.HorizontalAlignment = HorizontalAlignment.Left; rem.Margin = new Thickness(0, 20, 0, 4); rem.IsEnabled = c.Kind != "" || Set.Boxes.Count(b => b.Kind == "") > 1; p.Children.Add(rem); return g;
        }
        void Later() { later.Stop(); later.Start(); }

        UIElement LookPage()
        {
            var p = Page(); Head(p, "Theme"); var w = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 0, -4, 0) }; p.Children.Add(w); Slider s = null; Func<bool> glass = () => Theme.Get(Set.Theme).Glass;
            foreach (var x in Theme.All)
            {
                string key = x.Key; var t = x.Value; var pic = new Border { Height = 58, CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 9, 9, 0), Background = t.Glass ? (Brush)new LinearGradientBrush(Look.C("#3B4B6B", Colors.Gray), Look.C("#23202E", Colors.Gray), 40) : Look.B(t.Back), BorderThickness = new Thickness(1), BorderBrush = Look.B("#808080", 0.3) }; var lines = new StackPanel(); pic.Child = lines;
                foreach (var q in new[] { new { l = 46, o = 0.95 }, new { l = 78, o = 0.45 }, new { l = 62, o = 0.45 } }) lines.Children.Add(new Border { Height = 5, Width = q.l, CornerRadius = new CornerRadius(2.5), Background = Look.B(t.Text), Opacity = q.o, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 7) });
                var all = new StackPanel(); all.Children.Add(pic); var n = Ui.Text(key, 12.5, "Text", FontWeights.SemiBold); n.Margin = new Thickness(2, 7, 0, 0); all.Children.Add(n);
                var r = new RadioButton { Content = all, GroupName = "theme", IsChecked = key == Set.Theme, Style = (Style)Resources["Pick"], Margin = new Thickness(4) }; AutomationProperties.SetName(r, key); r.Checked += delegate { Set.Theme = key; s.Value = glass() ? Set.GlassTint : Set.Opacity; mgr.ApplyLook(); mgr.Save(); }; w.Children.Add(r);
            }
            Head(p, "Background", "Left: see more of your wallpaper. Right: darker and easier to read."); s = new Slider { Minimum = 0, Maximum = 1, Value = glass() ? Set.GlassTint : Set.Opacity, Style = (Style)Resources["Slide"], SmallChange = 0.02, LargeChange = 0.1 }; AutomationProperties.SetName(s, "Background"); s.ValueChanged += delegate { if (glass()) Set.GlassTint = s.Value; else Set.Opacity = s.Value; mgr.ApplyLook(); Later(); }; p.Children.Add(s); return p;
        }
        void Missing(Panel p, string kind, string text)
        { if (mgr.Tools.Has(kind)) return; var b = Btn("Add the box", "Main", delegate { mgr.AddBox(kind); Show2(); }); b.HorizontalAlignment = HorizontalAlignment.Left; Head(p, "You don't have this box yet", text); p.Children.Add(b); }

        UIElement FocusPage()
        {
            var p = Page(); Missing(p, "todo", "The to-do list keeps your tasks and reminds you."); Missing(p, "focus", "The focus timer splits work into rounds with breaks."); Head(p, "Focus and break");
            p.Children.Add(Chips("focus", Toolbox.Lengths, v => v[0] + " + " + v[1] + " min", Toolbox.Lengths.FirstOrDefault(v => v[0] == Set.FocusMinutes && v[1] == Set.BreakMinutes), v => { Set.FocusMinutes = v[0]; Set.BreakMinutes = v[1]; mgr.Tools.Focus.Resize(); }));
            Head(p, "Remind me to take a break", "After this long at the PC. Works while you have the focus timer box."); p.Children.Add(Chips("rest", Toolbox.Rests, v => v == 0 ? "Never" : Words.Length(v * 60), Set.BreakReminder, v => Set.BreakReminder = v));
            Head(p, "Sound"); p.Children.Add(Card(Switch("Play a sound with reminders", "Messages wait until a fullscreen game or film ends.", Set.Sounds, v => Set.Sounds = v))); return p;
        }
        UIElement TimePage()
        {
            var p = Page(); Missing(p, "time", "Screen time shows how long you use each program. Nothing is counted without the box."); Head(p, "Counting", "The program in front counts, and one that plays sound on your other screen. Only its name and the time are saved, on this PC."); p.Children.Add(Card(Switch("Count my screen time", null, !Set.TimePaused, v => { Set.TimePaused = !v; mgr.Tools.Tell(); })));
            if (Set.TimeIgnored.Count > 0)
            {
                Head(p, "Not counted"); var rows = new List<UIElement>(); foreach (string x in Set.TimeIgnored) { string path = x; var d = new DockPanel { Margin = new Thickness(12, 4, 6, 4) }; var b = Btn("Count again", "Btn", delegate { Set.TimeIgnored.Remove(path); mgr.Save(); mgr.Tools.Tell(); Show2(); }); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); d.Children.Add(Ui.Text(ScreenTime.NameOf(path), 13, "Text", FontWeights.Normal)); rows.Add(d); } p.Children.Add(Card(rows.ToArray()));
            }
            Head(p, "History"); var del = Btn("Delete the history", "Btn", delegate { if (mgr.Tools.AskForget()) Show2(); }); del.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(del); return p;
        }
        UIElement WindowsPage()
        {
            var p = Page(); Head(p, "Windows"); p.Children.Add(Card(Switch("Start DesktopBoxes when I sign in", null, Program.AutoStart, v => Program.AutoStart = v), Switch("Hide the normal desktop icons", "Only while DesktopBoxes is running.", Set.HideDesktopIcons, v => { Set.HideDesktopIcons = v; Native.ShowDesktopIcons(!v); })));
            Head(p, "Keyboard"); p.Children.Add(Ui.Text("Ctrl + Alt + Z shows or hides all boxes.", 13, "Muted", FontWeights.Normal, true)); Head(p, "Version"); p.Children.Add(Ui.Text("DesktopBoxes " + typeof(SettingsWindow).Assembly.GetName().Version.ToString(3), 13, "Muted", FontWeights.Normal)); return p;
        }
    }
}

// DesktopBoxes - a small personal desktop organizer.
// No network code. Sorting is only visual: files stay where they are on the Desktop.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Serialization;
using VB = Microsoft.VisualBasic.FileIO;
using WF = System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("DesktopBoxes")]
[assembly: System.Reflection.AssemblyVersion("1.1.1.0")]

namespace DesktopBoxes
{
    // ------------------------------------------------------------------ settings
    public class BoxConfig
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Title = "New box";
        public string Types = "";          // "pdf, docx", "folder", or "*" for everything else
        public string Color = "#38BDF8";
        public double X = double.NaN, Y = double.NaN, W = 310, H = 230;
        public bool Rolled, Locked, Pinned, Grid;
        public string Sort = "name";       // "manual" uses Order
        public bool HideTools;             // hides search, lock and pin in the title bar
        public bool HideSizes;             // hides "2.3 KB" in list view
        public List<string> Order = new List<string>();

        public BoxConfig() { }
        public BoxConfig(string title, string types, string color, bool grid)
        { Title = title; Types = types; Color = color; Grid = grid; }

        public string[] TypeList()
        {
            return (Types ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim().TrimStart('.').ToLowerInvariant()).Where(t => t != "").ToArray();
        }
    }

    public class Assignment { public string Path; public string BoxId; }

    public class Config
    {
        public string Theme = "Frosty Glass";
        public double GlassTint = 0.15;    // same tint strength as the Windhawk FrostyGlass theme
        public double Opacity = 0.82;
        public bool HideDesktopIcons;
        public List<BoxConfig> Boxes = new List<BoxConfig>();
        public List<Assignment> Assignments = new List<Assignment>();
        public List<string> Removed = new List<string>();   // kept out of every box; the files are untouched

        [XmlIgnore] public string FilePath;

        public static Config Load(string path)
        {
            Config c = null;
            if (File.Exists(path))
            {
                try { using (var s = File.OpenRead(path)) c = (Config)new XmlSerializer(typeof(Config)).Deserialize(s); }
                catch (Exception)
                {
                    // Keep the unreadable file so nothing is lost, then start fresh.
                    File.Copy(path, path + ".broken", true);
                }
            }
            if (c == null) c = new Config();
            if (c.Boxes.Count == 0) c.Boxes = Defaults();
            c.FilePath = path;
            return c;
        }

        public void Save()
        {
            string tmp = FilePath + ".tmp";
            using (var s = File.Create(tmp)) new XmlSerializer(typeof(Config)).Serialize(s, this);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
        }

        static List<BoxConfig> Defaults()
        {
            return new List<BoxConfig> {
                new BoxConfig("Shortcuts", "lnk, url", "#38BDF8", true),
                new BoxConfig("Documents", "pdf, doc, docx, txt, md, rtf, odt, xls, xlsx, csv, ppt, pptx", "#818CF8", false),
                new BoxConfig("Images & Media", "jpg, jpeg, png, gif, bmp, webp, heic, tif, tiff, svg, psd, mp4, mkv, avi, mov, webm, mp3, wav, flac, m4a, ogg", "#F472B6", true),
                new BoxConfig("Folders", "folder", "#A78BFA", false),
                new BoxConfig("Apps & Installers", "exe, msi, msix, appx, bat, cmd, ps1", "#FBBF24", false),
                new BoxConfig("Archives", "zip, rar, 7z, tar, gz, iso", "#FB923C", false),
                new BoxConfig("Code", "js, ts, py, cs, cpp, c, h, java, rs, go, html, css, json, xml, yml, yaml, toml, sql, lua", "#34D399", false),
                new BoxConfig("Everything else", "*", "#94A3B8", false),
            };
        }

        public BoxConfig BoxFor(string path, bool isDir)
        {
            var a = Assignments.FirstOrDefault(x => Same(x.Path, path));
            if (a != null)
            {
                var chosen = Boxes.FirstOrDefault(b => b.Id == a.BoxId);
                if (chosen != null) return chosen;
            }
            string key = isDir ? "folder" : Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            return Boxes.FirstOrDefault(b => key != "" && b.TypeList().Contains(key))
                ?? Boxes.FirstOrDefault(b => b.TypeList().Contains("*"))
                ?? Boxes.Last(); // never let a file silently disappear from view
        }

        public bool IsRemoved(string path) { return Removed.Any(p => Same(p, path)); }

        public void Assign(string path, string boxId)
        {
            Removed.RemoveAll(p => Same(p, path)); // choosing a box puts a removed item back
            Assignments.RemoveAll(x => Same(x.Path, path));
            Assignments.Add(new Assignment { Path = path, BoxId = boxId });
        }

        public static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    public class Theme
    {
        public string Back, Text, Muted;
        public bool Glass;
        public static readonly Dictionary<string, Theme> All = new Dictionary<string, Theme> {
            { "Frosty Glass", new Theme { Back = "#171717", Text = "#FFFFFF", Muted = "#C5FFFFFF", Glass = true } },
            { "Night",  new Theme { Back = "#111827", Text = "#F1F5F9", Muted = "#94A3B8" } },
            { "Forest", new Theme { Back = "#0B1A12", Text = "#D1FAE5", Muted = "#6EA58A" } },
            { "Amber",  new Theme { Back = "#1A1410", Text = "#FEF3C7", Muted = "#B89B6A" } },
            { "Black",  new Theme { Back = "#000000", Text = "#FFFFFF", Muted = "#A3A3A3" } },
            { "Light",  new Theme { Back = "#F8FAFC", Text = "#0F172A", Muted = "#52627A" } },
        };
        public static Theme Get(string n) { return n != null && All.ContainsKey(n) ? All[n] : All["Night"]; }
    }

    // ------------------------------------------------------------------ files
    public class Item : INotifyPropertyChanged
    {
        public string FullPath { get; set; }
        public string Name { get; set; }
        public string Info { get; set; }
        public bool IsDir;
        public long Size;
        public DateTime Modified;
        public FileAttributes Attr;
        ImageSource icon;
        public ImageSource Icon
        {
            get { return icon; }
            set { icon = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Icon")); }
        }
        public event PropertyChangedEventHandler PropertyChanged;

        public static bool HidesExtension(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".lnk" || e == ".url";
        }

        public static Item From(FileSystemInfo f)
        {
            var i = new Item();
            i.FullPath = f.FullName;
            i.IsDir = f is DirectoryInfo;
            i.Name = !i.IsDir && HidesExtension(f.Name) ? Path.GetFileNameWithoutExtension(f.Name) : f.Name;
            i.Modified = f.LastWriteTime;
            i.Attr = f.Attributes;
            if (i.IsDir) i.Info = "folder";
            else { i.Size = ((FileInfo)f).Length; i.Info = Human(i.Size); }
            return i;
        }

        static string Human(long n)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            double d = n; int k = 0;
            while (d >= 1024 && k < 4) { d /= 1024; k++; }
            return d.ToString(k == 0 ? "0" : "0.#") + " " + u[k];
        }
    }

    // Reads and writes Windows shortcuts (.lnk).
    public static class Shortcut
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int max, IntPtr data, uint flags);
            void GetIDList(out IntPtr list); void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder s, int max); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder s, int max); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder s, int max); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetHotkey(out short k); void SetHotkey(short k); void GetShowCmd(out int c); void SetShowCmd(int c);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder s, int max, out int index); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint reserved); void Resolve(IntPtr window, uint flags); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
        }

        public static void Create(string link, string target)
        {
            var l = (IShellLinkW)new ShellLink();
            l.SetPath(target);
            // Programs expect to start in their own folder.
            string dir = Directory.Exists(target) ? target : Path.GetDirectoryName(target);
            l.SetWorkingDirectory(dir);
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)l).Save(link, true);
            Marshal.FinalReleaseComObject(l);
        }

        // Where a shortcut points, or null.
        public static string Target(string link)
        {
            try
            {
                var l = (IShellLinkW)new ShellLink(); var s = new System.Text.StringBuilder(1024);
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)l).Load(link, 0);
                l.GetPath(s, s.Capacity, IntPtr.Zero, 4);
                Marshal.FinalReleaseComObject(l);
                return s.Length == 0 ? null : s.ToString();
            }
            catch (Exception) { return null; }
        }
    }

    // Loads icons and picture thumbnails on one background thread.
    public static class Icons
    {
        static readonly Queue<Item> queue = new Queue<Item>();
        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>();
        static Thread worker;
        static readonly string[] pictures = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff" };

        static string Key(Item i) { return i.FullPath + "|" + i.Modified.Ticks + "|" + i.Size; }

        public static void Request(Item i)
        {
            lock (queue)
            {
                ImageSource hit;
                if (cache.TryGetValue(Key(i), out hit)) { i.Icon = hit; return; }
                queue.Enqueue(i);
                if (worker == null)
                {
                    worker = new Thread(Loop) { IsBackground = true };
                    worker.SetApartmentState(ApartmentState.STA);
                    worker.Start();
                }
                Monitor.Pulse(queue);
            }
        }

        static void Loop()
        {
            while (true)
            {
                Item i;
                lock (queue) { while (queue.Count == 0) Monitor.Wait(queue); i = queue.Dequeue(); }
                ImageSource img = null;
                try { img = Load(i); } catch (Exception) { /* a missing icon is harmless */ }
                if (img == null) continue;
                lock (queue) { if (cache.Count > 1500) cache.Clear(); cache[Key(i)] = img; }
                i.Icon = img; // WPF moves simple property-change notifications to the UI thread
            }
        }

        static ImageSource Load(Item i)
        {
            // Cloud-only files (OneDrive): never trigger a download just for a thumbnail.
            bool offline = ((int)i.Attr & (0x1000 | 0x40000 | 0x400000)) != 0;
            bool thumb = !i.IsDir && !offline && pictures.Contains(Path.GetExtension(i.FullPath).ToLowerInvariant());
            Guid iid = typeof(Native.IShellItemImageFactory).GUID;
            Native.IShellItemImageFactory f;
            Native.SHCreateItemFromParsingName(i.FullPath, IntPtr.Zero, ref iid, out f);
            IntPtr bmp = IntPtr.Zero;
            try
            {
                int hr = f.GetImage(new Native.SIZE { cx = 64, cy = 64 }, thumb ? 0 : 4 /* icon only */, out bmp);
                if (hr != 0) hr = f.GetImage(new Native.SIZE { cx = 64, cy = 64 }, 4, out bmp);
                if (hr != 0) return null;
                var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { if (bmp != IntPtr.Zero) Native.DeleteObject(bmp); Marshal.ReleaseComObject(f); }
        }
    }

    // ------------------------------------------------------------------ Windows calls
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)]
        public struct WINDOWPOS { public IntPtr hwnd, after; public int x, y, cx, cy; public uint flags; }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IShellItemImageFactory
        { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bmp); }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        public static extern void SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string s);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint which);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

        public static bool FullscreenAppRunning()
        {
            int s; // 2 = fullscreen app, 3 = fullscreen game, 4 = presentation
            return SHQueryUserNotificationState(out s) == 0 && s >= 2 && s <= 4;
        }

        // The window that carries the wallpaper (static or Wallpaper Engine).
        public static IntPtr WallpaperLayer()
        {
            IntPtr prog = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null);
            foreach (IntPtr parent in new[] { prog, IntPtr.Zero })
            {
                IntPtr w = IntPtr.Zero;
                while ((w = FindWindowEx(parent, w, "WorkerW", null)) != IntPtr.Zero)
                {
                    RECT r;
                    if (IsWindowVisible(w) && GetWindowRect(w, out r) && r.r - r.l > 600 && FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return w;
                }
            }
            return prog;
        }

        public static void ShowDesktopIcons(bool show)
        {
            foreach (string top in new[] { "Progman", "WorkerW" })
            {
                IntPtr w = IntPtr.Zero;
                while ((w = FindWindowEx(IntPtr.Zero, w, top, null)) != IntPtr.Zero)
                {
                    IntPtr view = FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (view == IntPtr.Zero) continue;
                    IntPtr list = FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
                    if (list != IntPtr.Zero) ShowWindow(list, show ? 8 : 0);
                }
            }
        }
    }

    // ------------------------------------------------------------------ look
    static class Look
    {
        public static Color C(string hex, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch (Exception) { return fallback; }
        }
        public static SolidColorBrush B(string hex) { return new SolidColorBrush(C(hex, Colors.SkyBlue)); }
        public static SolidColorBrush B(string hex, double alpha)
        { var c = C(hex, Colors.SkyBlue); c.A = (byte)(alpha * 255); return new SolidColorBrush(c); }

        // Border gradient of the FrostyGlass theme.
        public static Brush FrostEdge()
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(C("#50808080", Colors.Gray), 0));
            g.GradientStops.Add(new GradientStop(C("#50404040", Colors.Gray), 0.25));
            g.GradientStops.Add(new GradientStop(C("#50808080", Colors.Gray), 1));
            g.Freeze(); return g;
        }

        public static ResourceDictionary Styles()
        {
            return (ResourceDictionary)XamlReader.Parse(@"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Thumb' TargetType='Thumb'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Thumb'>
    <Border Background='{DynamicResource Muted}' Opacity='0.55' CornerRadius='3' Margin='1,0'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType='ScrollBar'><Setter Property='Width' Value='8'/><Setter Property='MinWidth' Value='8'/><Setter Property='Template'><Setter.Value>
    <ControlTemplate TargetType='ScrollBar'><Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb Style='{StaticResource Thumb}'/></Track.Thumb></Track></ControlTemplate>
  </Setter.Value></Setter></Style>
  <Style TargetType='ListBoxItem'>
    <Setter Property='ToolTip' Value='{Binding Name}'/><Setter Property='AutomationProperties.Name' Value='{Binding Name}'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
      <Border x:Name='b' Background='Transparent' CornerRadius='6' Padding='4,3'><ContentPresenter/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
        <Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Select}'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <DataTemplate x:Key='Row'><DockPanel>
    <Image Source='{Binding Icon}' Width='18' Height='18' Margin='0,0,8,0'/>
    <TextBlock DockPanel.Dock='Right' Text='{Binding Info}' Visibility='{DynamicResource Sizes}' Foreground='{DynamicResource Muted}' FontSize='11' Margin='8,0,2,0' VerticalAlignment='Center'/>
    <TextBlock Text='{Binding Name}' Foreground='{DynamicResource Text}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center'/></DockPanel></DataTemplate>
  <DataTemplate x:Key='Tile'><StackPanel Width='74'>
    <Image Source='{Binding Icon}' Width='44' Height='44' Margin='0,2,0,4'/>
    <TextBlock Text='{Binding Name}' Foreground='{DynamicResource Text}' FontSize='11' TextAlignment='Center' TextWrapping='Wrap' TextTrimming='CharacterEllipsis' MaxHeight='30'/></StackPanel></DataTemplate>
  <Style x:Key='Glyph' TargetType='Button'><Setter Property='Foreground' Value='{DynamicResource Muted}'/><Setter Property='FontFamily' Value='Segoe MDL2 Assets'/>
    <Setter Property='FontSize' Value='12'/><Setter Property='Width' Value='24'/><Setter Property='Height' Value='24'/><Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='Transparent' CornerRadius='5'>
      <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#33808080'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType='ContextMenu'><Setter Property='Foreground' Value='{DynamicResource Text}'/><Setter Property='FontSize' Value='12.5'/><Setter Property='HasDropShadow' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
      <Border Background='{DynamicResource MenuBack}' BorderBrush='{DynamicResource Edge}' BorderThickness='1' CornerRadius='10' Padding='4'><StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/></Border>
    </ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType='MenuItem'><Setter Property='Foreground' Value='{DynamicResource Text}'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'>
    <Border x:Name='b' Background='Transparent' CornerRadius='7' Padding='6,5,10,5'><Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width='22'/><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
      <TextBlock x:Name='check' Text='&#xE73E;' FontFamily='Segoe MDL2 Assets' FontSize='11' VerticalAlignment='Center' Visibility='Hidden'/>
      <ContentPresenter Grid.Column='1' ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>
      <TextBlock x:Name='arrow' Grid.Column='2' Text='&#xE76C;' FontFamily='Segoe MDL2 Assets' FontSize='9' Margin='18,0,0,0' VerticalAlignment='Center' Visibility='Collapsed'/>
      <Popup x:Name='PART_Popup' Placement='Right' HorizontalOffset='8' AllowsTransparency='True' Focusable='False' IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}'>
        <Border Background='{DynamicResource MenuBack}' BorderBrush='{DynamicResource Edge}' BorderThickness='1' CornerRadius='10' Padding='4'><StackPanel IsItemsHost='True'/></Border></Popup>
    </Grid></Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
      <Trigger Property='IsChecked' Value='True'><Setter TargetName='check' Property='Visibility' Value='Visible'/></Trigger>
      <Trigger Property='HasItems' Value='True'><Setter TargetName='arrow' Property='Visibility' Value='Visible'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.4'/></Trigger>
    </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='{x:Static MenuItem.SeparatorStyleKey}' TargetType='Separator'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'>
    <Border Height='1' Margin='8,4' Background='{DynamicResource Edge}'/></ControlTemplate></Setter.Value></Setter></Style>
</ResourceDictionary>");
        }
    }

    // Copies the desktop layer on the graphics card and hands back a picture 8 times smaller.
    // Only the desktop window is captured, never other windows. Nothing is saved to disk.
    sealed class DesktopCapture : IDisposable
    {
        [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IItemInterop { IntPtr CreateForWindow(IntPtr window, ref Guid iid); IntPtr CreateForMonitor(IntPtr monitor, ref Guid iid); }
        [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISurfaceAccess { IntPtr GetInterface(ref Guid iid); }
        [StructLayout(LayoutKind.Sequential)] struct TextureDesc { public int W, H, Mips, Array, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
        [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Data; public int Row, Depth; }
        [DllImport("d3d11.dll", PreserveSig = false)]
        static extern void D3D11CreateDevice(IntPtr adapter, int type, IntPtr software, uint flags, IntPtr levels, int count, uint sdk, out IntPtr device, IntPtr got, out IntPtr context);
        [DllImport("d3d11.dll", PreserveSig = false)] static extern void CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);
        delegate int CreateTexture(IntPtr self, ref TextureDesc d, IntPtr init, out IntPtr texture);
        delegate int CreateView(IntPtr self, IntPtr resource, IntPtr desc, out IntPtr view);
        delegate void CopyRegion(IntPtr self, IntPtr dst, int dstSub, int x, int y, int z, IntPtr src, int srcSub, IntPtr box);
        delegate void MakeMips(IntPtr self, IntPtr view);
        delegate int MapFn(IntPtr self, IntPtr resource, int sub, int type, int flags, out Mapped m);
        delegate void UnmapFn(IntPtr self, IntPtr resource, int sub);

        const int Bgra = 87;
        static Guid textureId = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        IntPtr device, context, mips, view, staging;
        CopyRegion copy; MakeMips makeMips; MapFn map; UnmapFn unmap;
        Windows.Graphics.Capture.Direct3D11CaptureFramePool pool;
        Windows.Graphics.Capture.GraphicsCaptureSession session;
        Windows.Graphics.SizeInt32 size;
        public readonly IntPtr Window;
        public int W, H;

        public DesktopCapture(IntPtr window)
        {
            Window = window;
            try { Open(); } catch (Exception) { Dispose(); throw; }
        }

        // Calls a DirectX method by its position in the interface.
        static T Method<T>(IntPtr o, int index) where T : class
        { return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), index * IntPtr.Size), typeof(T)); }

        void Open()
        {
            D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out device, IntPtr.Zero, out context);
            Guid id = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); IntPtr dxgi, raw;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, ref id, out dxgi));
            try { CreateDirect3D11DeviceFromDXGIDevice(dxgi, out raw); } finally { Marshal.Release(dxgi); }
            var shared = (Windows.Graphics.DirectX.Direct3D11.IDirect3DDevice)Marshal.GetObjectForIUnknown(raw); Marshal.Release(raw);

            var maker = (IItemInterop)System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeMarshal.GetActivationFactory(typeof(Windows.Graphics.Capture.GraphicsCaptureItem));
            id = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            raw = maker.CreateForWindow(Window, ref id);
            var item = (Windows.Graphics.Capture.GraphicsCaptureItem)Marshal.GetObjectForIUnknown(raw); Marshal.Release(raw);
            size = item.Size; W = size.Width / 8; H = size.Height / 8;
            if (W < 8 || H < 8) throw new InvalidOperationException("The desktop is too small.");

            copy = Method<CopyRegion>(context, 46); makeMips = Method<MakeMips>(context, 54);
            map = Method<MapFn>(context, 14); unmap = Method<UnmapFn>(context, 15);
            var create = Method<CreateTexture>(device, 5);
            var d = new TextureDesc { W = size.Width, H = size.Height, Mips = 4, Array = 1, Format = Bgra, Samples = 1, Bind = 8 | 32, Misc = 1 };
            Marshal.ThrowExceptionForHR(create(device, ref d, IntPtr.Zero, out mips));
            Marshal.ThrowExceptionForHR(Method<CreateView>(device, 7)(device, mips, IntPtr.Zero, out view));
            d = new TextureDesc { W = W, H = H, Mips = 1, Array = 1, Format = Bgra, Samples = 1, Usage = 3, Cpu = 0x20000 };
            Marshal.ThrowExceptionForHR(create(device, ref d, IntPtr.Zero, out staging));

            pool = Windows.Graphics.Capture.Direct3D11CaptureFramePool.CreateFreeThreaded(shared, Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
            session.IsBorderRequired = false;
            try { SlowDown(session); } catch (Exception) { /* older Windows 11: every frame is delivered, which also works */ }
            session.StartCapture();
        }

        static void SlowDown(Windows.Graphics.Capture.GraphicsCaptureSession s) { s.MinUpdateInterval = TimeSpan.FromMilliseconds(30); }

        // Fills the buffer with the newest picture, or returns false when nothing changed on the desktop.
        public bool Next(byte[] into)
        {
            Windows.Graphics.Capture.Direct3D11CaptureFrame frame = null, newer;
            while ((newer = pool.TryGetNextFrame()) != null) { if (frame != null) frame.Dispose(); frame = newer; }
            if (frame == null) return false;
            using (frame)
            {
                if (frame.ContentSize.Width != size.Width || frame.ContentSize.Height != size.Height) throw new InvalidOperationException("The desktop size changed.");
                using (var surface = frame.Surface)
                {
                    IntPtr texture = ((ISurfaceAccess)(object)surface).GetInterface(ref textureId);
                    copy(context, mips, 0, 0, 0, 0, texture, 0, IntPtr.Zero);
                    Marshal.Release(texture);
                }
            }
            makeMips(context, view);
            copy(context, staging, 0, 0, 0, 0, mips, 3, IntPtr.Zero);
            Mapped m; Marshal.ThrowExceptionForHR(map(context, staging, 0, 1, 0, out m));
            for (int y = 0; y < H; y++) Marshal.Copy(new IntPtr(m.Data.ToInt64() + (long)y * m.Row), into, y * W * 4, W * 4);
            unmap(context, staging, 0);
            return true;
        }

        public void Dispose()
        {
            if (session != null) session.Dispose();
            if (pool != null) pool.Dispose();
            foreach (IntPtr p in new[] { staging, view, mips, context, device }) if (p != IntPtr.Zero) Marshal.Release(p);
            staging = view = mips = context = device = IntPtr.Zero; session = null; pool = null;
        }
    }

    // Live frosted background, blurred in memory. Works with Windows transparency switched off.
    // Uses the graphics card; if that is not possible it falls back to a slower snapshot.
    public static class Glass
    {
        const int Shrink = 8;
        public static WriteableBitmap Current;   // belongs to the UI thread
        public static volatile bool Active;      // false while the theme is off or the boxes are hidden
        public static volatile bool Live;        // true while the graphics card delivers the picture
        public static event Action Changed;      // raised on the background thread
        public static int Frames;
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static readonly object gate = new object();
        static Thread worker;
        static byte[] ready, last, blurred, eased, shown;
        static float[] level;
        static int[] sumA, sumB;                 // reused, so a live wallpaper does not fill up memory
        static int readyW, readyH;
        static bool waiting;
        static readonly List<Int32Rect> pending = new List<Int32Rect>();   // parts changed since the last Present
        static readonly List<IntPtr> boxes = new List<IntPtr>();
        static int[] stamp; static int turn;     // when each pixel was last worked on
        public static bool SkipCovered = true;   // no work for boxes hidden behind other windows

        public static void Watch(IntPtr box) { lock (boxes) boxes.Add(box); }
        public static void Unwatch(IntPtr box) { lock (boxes) boxes.Remove(box); }
        static ImageBrush grain;

        public static void SetActive(bool on)
        {
            Active = on;
            if (worker == null && on) { worker = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; worker.Start(); }
            wake.Set();
        }

        static void Loop()
        {
            DesktopCapture cap = null; byte[] px = null; int failures = 0;
            var check = Stopwatch.StartNew(); bool busy = false;
            var since = Stopwatch.StartNew(); bool settled = true, have = false;
            var areas = new List<Int32Rect>(); var places = new Dictionary<IntPtr, Native.RECT>(); var moved = new Stopwatch(); var look = new Stopwatch(); var covered = new HashSet<IntPtr>();
            while (true)
            {
                if (!Active) { if (cap != null) { cap.Dispose(); cap = null; } Live = false; wake.WaitOne(); continue; }
                if (failures >= 3) // no graphics card support: slow snapshots
                {
                    Live = false; bool changed = false;
                    try { changed = Capture(); } catch (Exception) { /* keep the previous picture */ }
                    wake.WaitOne(Native.FullscreenAppRunning() ? 10000 : changed ? 1000 : 3000);
                    continue;
                }
                try
                {
                    if (check.ElapsedMilliseconds > 1000 || cap == null)
                    {
                        check.Restart(); busy = cap != null && Native.FullscreenAppRunning();
                        IntPtr desk = Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null);
                        if (cap != null && cap.Window != desk) { cap.Dispose(); cap = null; } // Explorer restarted
                        if (cap == null) { cap = new DesktopCapture(desk); px = new byte[cap.W * cap.H * 4]; have = false; }
                    }
                    // Leave the graphics card alone while a game or video is fullscreen.
                    if (busy) { wake.WaitOne(1000); continue; }
                    if (since.ElapsedMilliseconds < 30) { wake.WaitOne(15); continue; }

                    // Only the parts behind visible boxes are worked on; the whole picture while a box is being moved.
                    bool recheck = !look.IsRunning || look.ElapsedMilliseconds > 200; if (recheck) look.Restart();
                    if (FindAreas(cap, areas, places, covered, recheck)) moved.Restart();
                    if (moved.IsRunning && moved.ElapsedMilliseconds < 1000) { areas.Clear(); areas.Add(new Int32Rect(0, 0, cap.W, cap.H)); settled = false; }
                    if (areas.Count == 0) { wake.WaitOne(200); if (cap.Next(px)) have = true; settled = false; turn += 2; since.Restart(); continue; }

                    if (cap.Next(px)) { have = Live = true; failures = 0; settled = false; }
                    if (have && !settled)
                    {
                        double seconds = since.Elapsed.TotalSeconds; turn++; settled = true; bool visible = false;
                        foreach (var a in areas) { Smooth(px, cap.W, cap.H, a); if (!Settle(cap.W, cap.H, a, seconds, ref visible)) settled = false; }
                        if (visible || settled) Show(eased, cap.W, cap.H, areas);
                    }
                    since.Restart();
                    wake.WaitOne(15);
                }
                catch (Exception)
                {
                    if (cap != null) { cap.Dispose(); cap = null; }
                    failures++; wake.WaitOne(1500);
                }
            }
        }

        // Lists the parts of the picture behind the boxes that can be seen. True when a box moved.
        static bool FindAreas(DesktopCapture cap, List<Int32Rect> areas, Dictionary<IntPtr, Native.RECT> places, HashSet<IntPtr> covered, bool recheck)
        {
            Native.RECT desk; Native.GetWindowRect(cap.Window, out desk); bool moved = false; areas.Clear();
            IntPtr[] all; lock (boxes) all = boxes.ToArray();
            foreach (IntPtr b in all)
            {
                Native.RECT r, was;
                if (!Native.IsWindowVisible(b) || !Native.GetWindowRect(b, out r)) continue;
                if (!places.TryGetValue(b, out was) || was.l != r.l || was.t != r.t || was.r != r.r || was.b != r.b) { moved = true; places[b] = r; }
                if (recheck) { if (SkipCovered && Covered(r, all)) covered.Add(b); else covered.Remove(b); }
                if (covered.Contains(b)) continue;
                const int slack = 4; // so the first step of a move already has a picture
                int x0 = Math.Max(0, (r.l - desk.l) / Shrink - slack), y0 = Math.Max(0, (r.t - desk.t) / Shrink - slack);
                int x1 = Math.Min(cap.W, (r.r - desk.l) / Shrink + 1 + slack), y1 = Math.Min(cap.H, (r.b - desk.t) / Shrink + 1 + slack);
                if (x1 > x0 && y1 > y0) areas.Add(new Int32Rect(x0, y0, x1 - x0, y1 - y0));
            }
            return moved;
        }

        // Looks at 5 x 5 spots of a box. Covered means that other windows are in front of all of them.
        static bool Covered(Native.RECT r, IntPtr[] all)
        {
            for (int i = 0; i < 25; i++)
            {
                var p = new Native.POINT { x = r.l + 12 + (r.r - r.l - 24) * (i % 5) / 4, y = r.t + 12 + (r.b - r.t - 24) * (i / 5) / 4 };
                if (Array.IndexOf(all, Native.GetAncestor(Native.WindowFromPoint(p), 2)) >= 0) return false;
            }
            return true;
        }

        // Fades towards the newest picture. Blurred, a wallpaper with blinking lights would make the
        // whole box flicker; this evens out quick changes and keeps slow movement. True when it has arrived.
        static bool Settle(int w, int h, Int32Rect a, double seconds, ref bool visible)
        {
            if (level == null || level.Length != w * h * 4) { level = new float[w * h * 4]; eased = new byte[level.Length]; shown = new byte[level.Length]; stamp = new int[w * h]; }
            float part = (float)(1 - Math.Exp(-seconds / 0.6)); bool there = true;
            for (int y = a.Y; y < a.Y + a.Height; y++)
                for (int x = a.X, n = y * w + a.X; x < a.X + a.Width; x++, n++)
                {
                    int age = turn - stamp[n]; if (age == 0) continue; // two boxes share this spot
                    bool stale = age > 1; stamp[n] = turn; // was out of sight: start from the real picture
                    for (int i = n * 4; i < n * 4 + 3; i++)
                    {
                        float d = blurred[i] - level[i];
                        if (stale) level[i] = blurred[i];
                        else { if (d > 0.5f || d < -0.5f) there = false; level[i] += d * part; }
                        byte v = (byte)(level[i] + 0.5f); eased[i] = v;
                        int off = v - shown[i]; if (off > 1 || off < -1) visible = true; // smaller steps can not be seen
                    }
                }
            return there;
        }

        static void Show(byte[] px, int w, int h, List<Int32Rect> parts)
        {
            lock (gate)
            {
                if (ready == null || ready.Length != px.Length) ready = new byte[px.Length];
                Buffer.BlockCopy(px, 0, ready, 0, px.Length); readyW = w; readyH = h; waiting = true;
                if (shown != null && shown.Length == px.Length) Buffer.BlockCopy(px, 0, shown, 0, px.Length);
                foreach (var p in parts) if (!pending.Contains(p)) pending.Add(p);
            }
            var c = Changed; if (c != null) c();
        }

        // UI thread: puts the newest picture on screen. True when the boxes must aim at a new bitmap.
        public static bool Present()
        {
            lock (gate)
            {
                if (!waiting) return false;
                waiting = false; Frames++; int w = readyW, h = readyH;
                bool fresh = Current == null || Current.PixelWidth != w || Current.PixelHeight != h;
                if (fresh) Current = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                if (fresh) Current.WritePixels(new Int32Rect(0, 0, w, h), ready, w * 4, 0);
                else foreach (var p in pending) if (p.X + p.Width <= w && p.Y + p.Height <= h) Current.WritePixels(p, ready, w * 4, (p.Y * w + p.X) * 4);
                pending.Clear();
                return fresh;
            }
        }

        public static bool Capture()
        {
            IntPtr layer = Native.WallpaperLayer();
            Native.RECT r;
            if (layer == IntPtr.Zero || !Native.GetWindowRect(layer, out r)) return false;
            int w = r.r - r.l, h = r.b - r.t, sw = w / Shrink, sh = h / Shrink;
            if (sw < 8 || sh < 8) return false;
            byte[] px = new byte[sw * sh * 4];
            using (var full = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            using (var small = new System.Drawing.Bitmap(sw, sh, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(full))
                {
                    IntPtr dc = g.GetHdc();
                    bool ok = Native.PrintWindow(layer, dc, 2);
                    g.ReleaseHdc(dc);
                    if (!ok) return false;
                }
                using (var g = System.Drawing.Graphics.FromImage(small))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    g.DrawImage(full, new System.Drawing.Rectangle(0, 0, sw, sh), 0, 0, w, h, System.Drawing.GraphicsUnit.Pixel);
                }
                var d = small.LockBits(new System.Drawing.Rectangle(0, 0, sw, sh), System.Drawing.Imaging.ImageLockMode.ReadOnly, small.PixelFormat);
                try { for (int y = 0; y < sh; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * sw * 4, sw * 4); }
                finally { small.UnlockBits(d); }
            }
            var whole = new Int32Rect(0, 0, sw, sh); Smooth(px, sw, sh, whole); px = blurred;
            if (last != null && last.Length == px.Length)
            {
                int most = 0;
                for (int i = 0; i < px.Length; i++) most = Math.Max(most, Math.Abs(px[i] - last[i]));
                if (most < 3) return false;
            }
            last = (byte[])px.Clone();
            Show(px, sw, sh, new List<Int32Rect> { whole });
            return true;
        }

        // Three passes of a 5 pixel average in each direction look the same as a Gaussian blur of
        // 2.45 pixels. At 1/8 size that is the FrostyGlass BlurAmount of 20.
        // Background thread only. Fills "blurred" inside the given part.
        static void Smooth(byte[] p, int w, int h, Int32Rect part)
        {
            if (blurred == null || blurred.Length != p.Length) { sumA = new int[p.Length]; sumB = new int[p.Length]; blurred = new byte[p.Length]; }
            // The blur reaches 6 pixels, so take that much more around the part.
            int x0 = Math.Max(0, part.X - 6), y0 = Math.Max(0, part.Y - 6), pw = Math.Min(w, part.X + part.Width + 6) - x0, ph = Math.Min(h, part.Y + part.Height + 6) - y0;
            int[] a = sumA, b = sumB;
            for (int y = 0; y < ph; y++) for (int i = y * pw * 4, s = ((y + y0) * w + x0) * 4, e = i + pw * 4; i < e; i++, s++) a[i] = p[s];
            for (int pass = 0; pass < 6; pass++)
            {
                bool across = pass < 3;
                int lines = across ? ph : pw, len = across ? pw : ph, step = across ? 4 : pw * 4, next = across ? pw * 4 : 4;
                for (int line = 0; line < lines; line++)
                    for (int c = 0; c < 3; c++)
                    {
                        int o = line * next + c, end = o + (len - 1) * step;
                        int sum = 3 * a[o] + a[Math.Min(end, o + step)] + a[Math.Min(end, o + 2 * step)];
                        for (int i = 0, at = o; i < len; i++, at += step)
                        {
                            b[at] = sum;
                            sum += a[Math.Min(end, at + 3 * step)] - a[Math.Max(o, at - 2 * step)];
                        }
                    }
                var t = a; a = b; b = t;
            }
            for (int y = part.Y; y < part.Y + part.Height; y++)
                for (int x = part.X; x < part.X + part.Width; x++)
                {
                    int i = (y * w + x) * 4, s = ((y - y0) * pw + x - x0) * 4;
                    for (int c = 0; c < 3; c++) blurred[i + c] = (byte)((a[s + c] + 7812) / 15625);
                    blurred[i + 3] = 255;
                }
        }

        // Barely visible noise: gives the frosted texture and hides color banding.
        public static Brush Grain
        {
            get
            {
                if (grain != null) return grain;
                var rnd = new Random(7); var b = new byte[128 * 128 * 4];
                for (int i = 0; i < b.Length; i += 4) { b[i] = b[i + 1] = b[i + 2] = 255; b[i + 3] = (byte)rnd.Next(0, 7); }
                var s = BitmapSource.Create(128, 128, 96, 96, PixelFormats.Bgra32, null, b, 512); s.Freeze();
                grain = new ImageBrush(s) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 128, 128) };
                grain.Freeze();
                return grain;
            }
        }
    }

    // ------------------------------------------------------------------ motion
    // A spring without overshoot. It can be re-aimed at any moment and keeps its speed.
    static class Spring
    {
        public static bool Enabled { get { return SystemParameters.ClientAreaAnimation; } } // Windows "Animation effects"
        public static void Step(ref double x, ref double v, double target, double response, double dt)
        {
            double w = 2 * Math.PI / response, d = x - target, k = (v + w * d) * dt, e = Math.Exp(-w * dt);
            x = target + (d + k) * e; v = (v - w * k) * e;
        }
    }

    // Lays out icons or rows. Items glide to their places, and make room at Gap while something is dragged.
    public class FlowPanel : Panel
    {
        public const double TileW = 82, TileH = 88, RowH = 26;
        class Spot { public double X, Y, VX, VY, TX, TY; public bool Waiting, OnTop; }
        readonly Dictionary<string, Spot> spots = new Dictionary<string, Spot>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> lifted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool tile, running; int gap = -1; TimeSpan last;

        public FlowPanel() { Background = Brushes.Transparent; Unloaded += delegate { Stop(); }; }

        public bool Tile { get { return tile; } set { if (tile != value) { tile = value; InvalidateMeasure(); } } }
        public int Gap { get { return gap; } set { if (gap != value) { gap = value; InvalidateMeasure(); InvalidateArrange(); } } }
        public bool Moving { get { return running; } }
        public void Lift(IEnumerable<string> paths) { lifted.UnionWith(paths); InvalidateMeasure(); InvalidateArrange(); }
        public void Unlift() { if (lifted.Count > 0) { lifted.Clear(); InvalidateMeasure(); InvalidateArrange(); } }

        // The item will appear at p and glide into its place from there.
        public void StartFrom(string path, Point p) { spots[path] = new Spot { X = p.X, Y = p.Y, Waiting = true, OnTop = true }; }

        static string Key(UIElement e) { var i = ((FrameworkElement)e).DataContext as Item; return i == null ? "" : i.FullPath; }
        List<string> Shown() { return InternalChildren.Cast<UIElement>().Select(Key).Where(k => !lifted.Contains(k)).ToList(); }
        public int RankOf(string path) { return Shown().FindIndex(k => Config.Same(k, path)); }
        public string PathAt(int rank) { var s = Shown(); return rank >= 0 && rank < s.Count ? s[rank] : null; }
        public string LastPath() { return Shown().LastOrDefault(); }
        public Point? Where(string path) { Spot s; return spots.TryGetValue(path, out s) ? new Point(s.X, s.Y) : (Point?)null; }

        int Columns(double width) { return tile ? Math.Max(1, (int)(width / TileW)) : 1; }
        double CellH { get { return tile ? TileH : RowH; } }

        // The place under the pointer.
        public int IndexAt(Point p)
        {
            int cols = Columns(ActualWidth);
            int col = Math.Max(0, Math.Min(cols - 1, (int)Math.Floor(p.X / (ActualWidth / cols))));
            int row = Math.Max(0, (int)Math.Floor(p.Y / CellH));
            return Math.Min(Shown().Count, row * cols + col);
        }

        protected override Size MeasureOverride(Size room)
        {
            double width = double.IsInfinity(room.Width) ? TileW : room.Width; int n = gap >= 0 ? 1 : 0;
            foreach (UIElement c in InternalChildren)
            {
                c.Measure(new Size(tile ? TileW : width, CellH));
                if (!lifted.Contains(Key(c))) n++;
            }
            int cols = Columns(width);
            return new Size(width, (n + cols - 1) / cols * CellH);
        }

        protected override Size ArrangeOverride(Size size)
        {
            int cols = Columns(size.Width), rank = 0; double cell = size.Width / cols, w = tile ? TileW : size.Width; bool move = false;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (UIElement c in InternalChildren)
            {
                string key = Key(c); bool up = lifted.Contains(key);
                c.Opacity = up ? 0 : 1; c.IsHitTestVisible = !up;
                if (up) { c.Arrange(new Rect(0, 0, w, CellH)); continue; }
                int slot = gap >= 0 && rank >= gap ? rank + 1 : rank; rank++;
                double x = Math.Round(slot % cols * cell + (cell - w) / 2), y = slot / cols * CellH;
                c.Arrange(new Rect(x, y, w, CellH));
                Spot s;
                if (!spots.TryGetValue(key, out s)) spots[key] = s = new Spot { X = x, Y = y };
                seen.Add(key); s.TX = x; s.TY = y; s.Waiting = false;
                if (!Spring.Enabled) { s.X = x; s.Y = y; }
                Place(c, s);
                if (s.X != x || s.Y != y) move = true;
            }
            foreach (string k in spots.Keys.Where(k => !seen.Contains(k) && !spots[k].Waiting).ToList()) spots.Remove(k);
            if (move && !running) { running = true; last = TimeSpan.Zero; CompositionTarget.Rendering += Tick; }
            return size;
        }

        static void Place(UIElement c, Spot s)
        {
            var m = c.RenderTransform as TranslateTransform;
            if (m == null || m.IsFrozen) c.RenderTransform = m = new TranslateTransform();
            m.X = s.X - s.TX; m.Y = s.Y - s.TY;
            int z = s.OnTop ? 1 : 0; if (GetZIndex(c) != z) SetZIndex(c, z);
        }

        void Tick(object o, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; if (now == last) return;
            double dt = last == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (now - last).TotalSeconds); last = now;
            bool any = false;
            foreach (UIElement c in InternalChildren)
            {
                Spot s; if (!spots.TryGetValue(Key(c), out s) || (s.X == s.TX && s.Y == s.TY && !s.OnTop)) continue;
                Spring.Step(ref s.X, ref s.VX, s.TX, 0.36, dt); Spring.Step(ref s.Y, ref s.VY, s.TY, 0.36, dt);
                if (Math.Abs(s.X - s.TX) < 0.2 && Math.Abs(s.Y - s.TY) < 0.2 && Math.Abs(s.VX) + Math.Abs(s.VY) < 6)
                { s.X = s.TX; s.Y = s.TY; s.VX = s.VY = 0; s.OnTop = false; }
                else any = true;
                Place(c, s);
            }
            if (!any) Stop();
        }
        void Stop() { if (running) { running = false; CompositionTarget.Rendering -= Tick; } }
    }

    // Turns mouse wheel steps into a glide.
    public class SmoothScroll
    {
        readonly ListBox list; ScrollViewer view; double x, v, target; bool running; TimeSpan last;
        public SmoothScroll(ListBox l)
        {
            list = l;
            l.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e) { By(-e.Delta * 0.8); e.Handled = true; };
            l.PreviewMouseLeftButtonDown += delegate { Stop(); };
            l.PreviewKeyDown += delegate { Stop(); };
            l.Unloaded += delegate { Stop(); };
        }
        public ScrollViewer View { get { return view ?? (view = BoxWindow.Find<ScrollViewer>(list)); } }
        public void By(double pixels)
        {
            if (View == null) return;
            if (!running) { x = target = View.VerticalOffset; v = 0; }
            target = Math.Round(Math.Max(0, Math.Min(View.ScrollableHeight, target + pixels)));
            if (!Spring.Enabled) { View.ScrollToVerticalOffset(target); return; }
            if (!running) { running = true; last = TimeSpan.Zero; CompositionTarget.Rendering += Tick; }
        }
        public void Stop() { if (running) { running = false; CompositionTarget.Rendering -= Tick; } }
        void Tick(object o, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; if (now == last) return;
            double dt = last == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (now - last).TotalSeconds); last = now;
            target = Math.Min(target, View.ScrollableHeight); // the content may have become shorter
            Spring.Step(ref x, ref v, target, 0.3, dt);
            if (Math.Abs(x - target) < 0.4 && Math.Abs(v) < 8) { View.ScrollToVerticalOffset(target); Stop(); }
            else View.ScrollToVerticalOffset(x);
        }
    }

    // One drag of items out of a box: the picture under the pointer and the gap that follows it.
    public class DragSession
    {
        public static DragSession Now;
        public readonly BoxWindow From; public readonly List<string> Paths; public BoxWindow Over;
        public int Ticks;
        readonly Window ghost; readonly Vector grab; readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        const double Edge = 26;
        double scale = 1, speed; bool landed; TimeSpan last;

        public DragSession(BoxWindow from, FrameworkElement lead, List<string> paths, Point grabbedAt)
        {
            From = from; Paths = paths; grab = (Vector)grabbedAt;
            double w = lead.ActualWidth, h = lead.ActualHeight, dpi = Math.Max(1, PresentationSource.FromVisual(lead).CompositionTarget.TransformToDevice.M11);
            var draw = new DrawingVisual();
            using (var dc = draw.RenderOpen())
            {
                dc.DrawRoundedRectangle(Look.B("#303030", 0.55), new Pen(Look.B("#808080", 0.4), 1), new Rect(0.5, 0.5, w - 1, h - 1), 7, 7);
                dc.DrawRectangle(new VisualBrush(lead) { Stretch = Stretch.None }, null, new Rect(0, 0, w, h));
            }
            var shot = new RenderTargetBitmap((int)Math.Ceiling(w * dpi), (int)Math.Ceiling(h * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32); shot.Render(draw); shot.Freeze();
            var g = new Grid { Width = w, Height = h, Margin = new Thickness(Edge), RenderTransform = zoom, RenderTransformOrigin = new Point(grab.X / w, grab.Y / h),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 5, Direction = 270, Opacity = 0.5 } };
            g.Children.Add(new Image { Source = shot, Stretch = Stretch.Fill });
            if (paths.Count > 1) g.Children.Add(new Border { Background = Look.B("#E5484D"), CornerRadius = new CornerRadius(9), MinWidth = 18, Height = 18, Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(0, -6, -6, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = paths.Count.ToString(), Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            ghost = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = null, ShowInTaskbar = false, ShowActivated = false, Topmost = true, IsHitTestVisible = false,
                ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, Content = g };
            // Mouse and drop targets see through the picture.
            ghost.SourceInitialized += delegate { var hw = new WindowInteropHelper(ghost).Handle; Native.SetWindowLong(hw, -20, Native.GetWindowLong(hw, -20) | 0x080000A0); };
        }

        public void Begin()
        {
            Now = this; Over = From;
            var p = From.Flow; int rank = p.RankOf(Paths[0]);
            Follow(); ghost.Show();
            p.Lift(Paths); p.Gap = Math.Min(rank, Math.Max(0, From.Items.Count - Paths.Count));
            CompositionTarget.Rendering += Tick;
        }

        public static Func<Point> PointerSource; // set only by the demo recorder
        static Point Pointer() { if (PointerSource != null) return PointerSource(); Native.POINT c; Native.GetCursorPos(out c); return new Point(c.x, c.y); }
        void Follow()
        {
            var m = PresentationSource.FromVisual(From).CompositionTarget.TransformFromDevice; var p = m.Transform(Pointer());
            ghost.Left = p.X - grab.X - Edge; ghost.Top = p.Y - grab.Y - Edge;
        }
        Point CornerIn(FlowPanel p) { return p.PointFromScreen(Pointer()) - grab; }

        void Tick(object o, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; if (now == last) return;
            double dt = last == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (now - last).TotalSeconds); last = now; Ticks++;
            Follow();
            if (Spring.Enabled) { Spring.Step(ref scale, ref speed, 1.1, 0.25, dt); zoom.ScaleX = zoom.ScaleY = scale; }
            if (Over != null) Over.DragHover(Pointer(), dt);
        }

        public void Enter(BoxWindow b) { if (Over == b) return; Leave(); Over = b; }
        public void Leave() { if (Over != null && Over.Flow != null) Over.Flow.Gap = -1; Over = null; }

        // Dropped on one of our boxes.
        public void Land(BoxWindow b)
        {
            landed = true;
            var p = b.Cfg.Rolled ? null : b.Flow; string before = null, after = null;
            if (p != null)
            {
                before = p.Gap < 0 ? null : p.PathAt(p.Gap); after = p.LastPath();
                foreach (string f in Paths) p.StartFrom(f, CornerIn(p));
                p.Gap = -1;
            }
            From.Flow.Unlift(); From.Flow.Gap = -1;
            b.PutAt(Paths, before, after);
        }

        public void End()
        {
            CompositionTarget.Rendering -= Tick; Leave(); Now = null;
            if (!landed && From.Flow != null) // cancelled or dropped elsewhere: glide home
            {
                if (From.IsVisible && PresentationSource.FromVisual(From.Flow) != null) foreach (string f in Paths) From.Flow.StartFrom(f, CornerIn(From.Flow));
                From.Flow.Unlift(); From.Flow.Gap = -1;
            }
            ghost.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(ghost.Close)); // after the item is back on screen
        }
    }

    // ------------------------------------------------------------------ one box
    public class BoxWindow : Window
    {
        const double HeaderH = 38;
        readonly Manager mgr;
        public readonly BoxConfig Cfg;
        public readonly ObservableCollection<Item> Items = new ObservableCollection<Item>();
        List<Item> all = new List<Item>();
        readonly Border frame = new Border(), tint = new Border(), grain = new Border();
        readonly ListBox list = new ListBox();
        readonly TextBox search = new TextBox();
        readonly TextBlock title = new TextBlock(), count = new TextBlock(), empty = new TextBlock(), hint = new TextBlock();
        readonly Border stripe = new Border();
        readonly Button lockBtn = new Button(), pinBtn = new Button();
        readonly Thumb grip = new Thumb();
        readonly Grid sbox = new Grid { Width = 84, Height = 22 };
        public readonly SmoothScroll Scroll;
        FlowPanel flow;
        Point dragStart;
        Item dragItem;
        bool selectOnUp;

        public BoxWindow(Manager m, BoxConfig c)
        {
            mgr = m; Cfg = c;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; AllowDrop = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 12.5;
            Resources = Look.Styles();
            Left = c.X; Top = c.Y; Width = c.W;
            Scroll = new SmoothScroll(list);
            Build();
            ApplyLook();
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x80); // keep out of Alt+Tab
                HwndSource.FromHwnd(h).AddHook(Hook);
                Glass.Watch(h); Closed += delegate { Glass.Unwatch(h); };
                Native.SetWindowPos(h, new IntPtr(1), 0, 0, 0, 0, 0x13);
            };
            DragOver += delegate(object s, DragEventArgs e)
            {
                e.Effects = !e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.None
                    : DragSession.Now == null && (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy;
                e.Handled = true;
                if (DragSession.Now != null) DragSession.Now.Enter(this);
            };
            DragLeave += delegate
            {
                // Also raised when moving between parts of this box, so check where the pointer is.
                Native.POINT p; Native.GetCursorPos(out p);
                if (DragSession.Now != null && DragSession.Now.Over == this && Native.WindowFromPoint(p) != new WindowInteropHelper(this).Handle) DragSession.Now.Leave();
            };
            Drop += delegate(object s, DragEventArgs e)
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                // Always answer "copy": a "move" answer would let Explorer delete the original.
                e.Effects = DragSession.Now == null && (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy; e.Handled = true;
                if (DragSession.Now != null) { DragSession.Now.Land(this); return; }
                if (files != null) Dispatcher.BeginInvoke(new Action(delegate { mgr.DropInto(Cfg, files); }));
            };
        }

        // Boxes live underneath normal windows unless pinned.
        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x46 && !Cfg.Pinned)
            {
                var p = (Native.WINDOWPOS)Marshal.PtrToStructure(l, typeof(Native.WINDOWPOS));
                p.after = new IntPtr(1); p.flags &= ~4u;
                Marshal.StructureToPtr(p, l, false);
            }
            return IntPtr.Zero;
        }

        Button Glyph(Button b, string tip, Action act)
        {
            b.Style = (Style)Resources["Glyph"]; b.ToolTip = tip;
            b.Click += delegate { act(); };
            return b;
        }

        // Slides the whole box to a new place.
        Point glide; double glideX, glideY, glideVX, glideVY; bool gliding; TimeSpan glideLast;
        public void GlideTo(Point to)
        {
            StopGlide();
            if (!Spring.Enabled) { Left = to.X; Top = to.Y; return; }
            glide = to; glideX = Left; glideY = Top; glideVX = glideVY = 0; glideLast = TimeSpan.Zero;
            gliding = true; CompositionTarget.Rendering += GlideTick;
        }
        void StopGlide() { if (gliding) { gliding = false; CompositionTarget.Rendering -= GlideTick; } }
        void GlideTick(object o, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; if (now == glideLast) return;
            double dt = glideLast == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (now - glideLast).TotalSeconds); glideLast = now;
            Spring.Step(ref glideX, ref glideVX, glide.X, 0.3, dt); Spring.Step(ref glideY, ref glideVY, glide.Y, 0.3, dt);
            if (Math.Abs(glideX - glide.X) < 0.5 && Math.Abs(glideY - glide.Y) < 0.5) { StopGlide(); glideX = glide.X; glideY = glide.Y; }
            Left = glideX; Top = glideY;
        }

        void Build()
        {
            frame.CornerRadius = new CornerRadius(12); frame.BorderThickness = new Thickness(1);
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderH) });
            root.RowDefinitions.Add(new RowDefinition());
            frame.Child = tint; tint.Child = grain; grain.Child = root; Content = frame;
            LocationChanged += delegate { AimGlass(); };
            SizeChanged += delegate { AimGlass(); };

            var head = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(10, 0, 6, 0) };
            root.Children.Add(head);
            stripe.Width = 4; stripe.Height = 16; stripe.CornerRadius = new CornerRadius(2); stripe.Margin = new Thickness(0, 0, 8, 0);
            head.Children.Add(stripe);

            var menuBtn = Glyph(new Button { Content = "\uE712" }, "Box menu", delegate { BoxMenu().IsOpen = true; });
            Glyph(pinBtn, "", delegate { Cfg.Pinned = !Cfg.Pinned; ApplyLook(); mgr.Save(); });
            Glyph(lockBtn, "", delegate { Cfg.Locked = !Cfg.Locked; ApplyLook(); mgr.Save(); });
            count.VerticalAlignment = VerticalAlignment.Center; count.FontSize = 11; count.Margin = new Thickness(6, 0, 4, 0);
            search.BorderThickness = new Thickness(1); search.FontSize = 11; search.Padding = new Thickness(4, 1, 4, 1);
            search.VerticalContentAlignment = VerticalAlignment.Center;
            var round = new Style(typeof(Border)); round.Setters.Add(new Setter(Border.CornerRadiusProperty, new CornerRadius(7))); search.Resources.Add(typeof(Border), round);
            search.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Search this box");
            hint.Text = "Search"; hint.FontSize = 11; hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center; hint.Margin = new Thickness(8, 0, 0, 0);
            search.TextChanged += delegate { hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Hidden; Filter(); };
            search.PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) search.Text = ""; };
            sbox.Children.Add(search); sbox.Children.Add(hint);
            foreach (UIElement e in new UIElement[] { menuBtn, pinBtn, lockBtn, count, sbox }) { DockPanel.SetDock(e, Dock.Right); head.Children.Add(e); }
            title.FontWeight = FontWeights.SemiBold; title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(0, 0, 8, 0);
            head.Children.Add(title);

            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount == 2) { Cfg.Rolled = !Cfg.Rolled; ApplyLook(); mgr.Save(); return; }
                if (Cfg.Locked) return;
                StopGlide(); double x0 = Left, y0 = Top;
                DragMove();
                if (Left == x0 && Top == y0) return; // only a click
                var to = mgr.Snap(this); Cfg.X = to.X; Cfg.Y = to.Y; mgr.Save();
                GlideTo(to);
            };
            head.MouseRightButtonUp += delegate { BoxMenu().IsOpen = true; };

            list.Background = Brushes.Transparent; list.BorderThickness = new Thickness(0); list.Margin = new Thickness(5, 0, 5, 8);
            list.SelectionMode = SelectionMode.Extended; list.ItemsSource = Items;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(list, false); // scroll by pixel, not by row
            list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(FlowPanel)));
            list.Loaded += delegate { Flow.Tile = Cfg.Grid; };
            Grid.SetRow(list, 1); root.Children.Add(list);
            empty.Text = "empty"; empty.Margin = new Thickness(14, 4, 0, 0); empty.IsHitTestVisible = false;
            Grid.SetRow(empty, 1); root.Children.Add(empty);

            grip.Width = 16; grip.Height = 16; grip.Cursor = Cursors.SizeNWSE;
            grip.HorizontalAlignment = HorizontalAlignment.Right; grip.VerticalAlignment = VerticalAlignment.Bottom;
            grip.Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Thumb'><Grid Background='Transparent'><Path Data='M4,12 L12,4 M8,12 L12,8' Stroke='{DynamicResource Muted}' StrokeThickness='1'/></Grid></ControlTemplate>");
            grip.DragDelta += delegate(object s, DragDeltaEventArgs e)
            {
                Width = Cfg.W = Math.Max(240, Width + e.HorizontalChange);
                Height = Cfg.H = Math.Max(110, Height + e.VerticalChange);
            };
            grip.DragCompleted += delegate { mgr.Save(); };
            Grid.SetRow(grip, 1); root.Children.Add(grip);

            list.PreviewMouseLeftButtonDown += ListDown;
            list.PreviewMouseMove += ListMove;
            list.PreviewMouseLeftButtonUp += delegate
            {
                if (selectOnUp && dragItem != null) list.SelectedItem = dragItem;
                selectOnUp = false; dragItem = null;
            };
            list.PreviewMouseRightButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                var i = ItemAt(e.OriginalSource);
                if (i != null && !list.SelectedItems.Contains(i)) list.SelectedItem = i;
                if (i == null) list.UnselectAll();
                e.Handled = true;
            };
            list.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                (ItemAt(e.OriginalSource) != null ? FileMenu() : BoxMenu()).IsOpen = true; e.Handled = true;
            };
            list.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.F5) { mgr.Refresh(); return; }
                if (list.SelectedItems.Count == 0) return;
                if (e.Key == Key.Enter) OpenSelected();
                else if (e.Key == Key.F2) mgr.Rename(Selected()[0]);
                else if (e.Key == Key.Delete) mgr.Recycle(Selected());
                else return;
                e.Handled = true;
            };
        }

        public static T Find<T>(DependencyObject d) where T : DependencyObject
        {
            for (int i = 0; d != null && i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i); var hit = c as T ?? Find<T>(c);
                if (hit != null) return hit;
            }
            return null;
        }
        public FlowPanel Flow { get { return flow ?? (flow = Find<FlowPanel>(list)); } }

        // While dragging over this box: open the gap under the pointer, and scroll near the edges.
        public void DragHover(Point screen, double dt)
        {
            if (Cfg.Rolled || Flow == null || Scroll.View == null) return;
            var at = Scroll.View.PointFromScreen(screen); double h = Scroll.View.ActualHeight, zone = Math.Min(30, h / 4), push = 0;
            if (at.Y < zone) push = at.Y - zone; else if (at.Y > h - zone) push = at.Y - h + zone;
            if (push != 0) { Scroll.Stop(); Scroll.View.ScrollToVerticalOffset(Scroll.View.VerticalOffset + Math.Max(-zone, Math.Min(zone, push)) * 14 * dt); }
            Flow.Gap = Flow.IndexAt(Flow.PointFromScreen(screen));
        }

        // Puts items before another one (or after the last visible one) and switches to the own order.
        public void PutAt(List<string> paths, string before, string after)
        {
            var order = all.Select(i => i.FullPath).Where(p => !paths.Any(x => Config.Same(x, p))).ToList();
            int at = before == null ? -1 : order.FindIndex(p => Config.Same(p, before));
            if (at < 0) at = after == null ? order.Count : order.FindIndex(p => Config.Same(p, after)) + 1;
            order.InsertRange(at, paths);
            Cfg.Order = order; Cfg.Sort = "manual";
            mgr.Adopt(Cfg, paths.Where(p => !all.Any(i => Config.Same(i.FullPath, p))));
        }

        static Item ItemAt(object source)
        {
            var d = source as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d == null ? null : ((ListBoxItem)d).DataContext as Item;
        }

        List<Item> Selected() { return list.SelectedItems.Cast<Item>().ToList(); }
        void OpenSelected() { foreach (var i in Selected()) mgr.Open(i.FullPath); }

        void ListDown(object s, MouseButtonEventArgs e)
        {
            dragItem = ItemAt(e.OriginalSource); selectOnUp = false;
            if (dragItem == null) return;
            if (e.ClickCount == 2) { var i = dragItem; dragItem = null; e.Handled = true; mgr.Open(i.FullPath); return; }
            dragStart = e.GetPosition(this);
            // Clicking an already selected file must not drop the multi-selection before a drag.
            if (list.SelectedItems.Contains(dragItem) && Keyboard.Modifiers == ModifierKeys.None) { selectOnUp = true; list.Focus(); e.Handled = true; }
        }

        void ListMove(object s, MouseEventArgs e)
        {
            if (dragItem == null || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - dragStart;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            if (!list.SelectedItems.Contains(dragItem)) list.SelectedItem = dragItem;
            var lead = dragItem; dragItem = null; selectOnUp = false;
            Drag(lead);
        }

        public void Drag(Item lead)
        {
            var box = (FrameworkElement)list.ItemContainerGenerator.ContainerFromItem(lead); if (box == null) return;
            var paths = Items.Where(i => i != lead && list.SelectedItems.Contains(i)).Select(i => i.FullPath).ToList(); paths.Insert(0, lead.FullPath);
            var at = box.TranslatePoint(new Point(), this); var grab = dragStart - (Vector)at;
            grab = new Point(Math.Max(0, Math.Min(box.ActualWidth, grab.X)), Math.Max(0, Math.Min(box.ActualHeight, grab.Y)));
            Scroll.Stop();
            var s = new DragSession(this, box, paths, grab);
            GiveFeedbackEventHandler cursor = delegate(object o, GiveFeedbackEventArgs e) { e.UseDefaultCursors = s.Over == null; if (s.Over != null) Mouse.SetCursor(Cursors.Arrow); e.Handled = true; };
            list.GiveFeedback += cursor;
            try { s.Begin(); DragDrop.DoDragDrop(list, new DataObject(DataFormats.FileDrop, paths.ToArray()), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
            finally { list.GiveFeedback -= cursor; s.End(); }
        }

        static MenuItem MI(string text, Action act, bool check = false)
        {
            var m = new MenuItem { Header = text, IsChecked = check };
            m.Click += delegate { act(); };
            return m;
        }

        ContextMenu FileMenu()
        {
            var sel = Selected();
            var m = new ContextMenu { Resources = Resources, PlacementTarget = this, Placement = PlacementMode.MousePoint };
            m.Items.Add(MI("Open", OpenSelected));
            m.Items.Add(MI("Show in File Explorer", delegate { mgr.Reveal(sel[0].FullPath); }));
            m.Items.Add(new Separator());
            var to = new MenuItem { Header = "Show in box" };
            foreach (var b in mgr.Config.Boxes)
            {
                var target = b;
                to.Items.Add(MI(b.Title.Replace("_", "__"), delegate { mgr.AssignTo(target, sel.Select(i => i.FullPath)); }, b == Cfg));
            }
            to.Items.Add(new Separator());
            to.Items.Add(MI("Automatic (by file type)", delegate { mgr.Unassign(sel.Select(i => i.FullPath)); }));
            m.Items.Add(to);
            var rem = MI("Remove", delegate { mgr.Remove(sel.Select(i => i.FullPath)); });
            rem.ToolTip = "Takes it out of all boxes. The file itself is not deleted.\nTo undo: right-click an empty spot in a box, then Put back.";
            m.Items.Add(rem);
            m.Items.Add(new Separator());
            var ren = MI("Rename", delegate { mgr.Rename(sel[0]); }); ren.IsEnabled = sel.Count == 1; m.Items.Add(ren);
            m.Items.Add(MI("Move to Recycle Bin", delegate { mgr.Recycle(sel); }));
            return m;
        }

        ContextMenu BoxMenu()
        {
            var m = new ContextMenu { Resources = Resources, PlacementTarget = this, Placement = PlacementMode.MousePoint };
            m.Items.Add(MI("List view", delegate { Cfg.Grid = false; ApplyLook(); mgr.Save(); }, !Cfg.Grid));
            m.Items.Add(MI("Icon view", delegate { Cfg.Grid = true; ApplyLook(); mgr.Save(); }, Cfg.Grid));
            m.Items.Add(new Separator());
            foreach (string k in new[] { "name", "newest", "size", "type" })
            {
                string mode = k;
                m.Items.Add(MI("Sort by " + k, delegate { Cfg.Sort = mode; SetItems(all); mgr.Save(); }, Cfg.Sort == k));
            }
            m.Items.Add(MI("My own order", delegate
            {
                if (Cfg.Order.Count == 0) Cfg.Order = all.Select(i => i.FullPath).ToList();
                Cfg.Sort = "manual"; SetItems(all); mgr.Save();
            }, Cfg.Sort == "manual"));
            m.Items.Add(new Separator());
            m.Items.Add(MI("Hide search, lock and pin", delegate { Cfg.HideTools = !Cfg.HideTools; ApplyLook(); mgr.Save(); }, Cfg.HideTools));
            var sizes = MI("Hide file sizes", delegate { Cfg.HideSizes = !Cfg.HideSizes; ApplyLook(); mgr.Save(); }, Cfg.HideSizes);
            sizes.IsEnabled = !Cfg.Grid; m.Items.Add(sizes); // icon view never shows them
            if (Cfg.HideTools)
            {
                m.Items.Add(MI("Lock position", delegate { Cfg.Locked = !Cfg.Locked; ApplyLook(); mgr.Save(); }, Cfg.Locked));
                m.Items.Add(MI("Keep on top", delegate { Cfg.Pinned = !Cfg.Pinned; ApplyLook(); mgr.Save(); }, Cfg.Pinned));
            }
            m.Items.Add(MI(Cfg.Rolled ? "Unroll" : "Roll up", delegate { Cfg.Rolled = !Cfg.Rolled; ApplyLook(); mgr.Save(); }));
            var gone = mgr.RemovedItems();
            if (gone.Count > 0)
            {
                var back = new MenuItem { Header = "Put back" };
                foreach (string p in gone.Take(25))
                {
                    string path = p;
                    string label = Item.HidesExtension(p) ? Path.GetFileNameWithoutExtension(p) : Path.GetFileName(p);
                    back.Items.Add(MI(label.Replace("_", "__"), delegate { mgr.PutBack(new[] { path }); }));
                }
                back.Items.Add(new Separator());
                back.Items.Add(MI("Everything (" + gone.Count + ")", delegate { mgr.PutBack(gone); }));
                m.Items.Add(back);
            }
            m.Items.Add(MI("Settings...", mgr.OpenSettings));
            return m;
        }

        // Shows the part of the blurred wallpaper that lies exactly behind this box.
        public void AimGlass()
        {
            if (!Theme.Get(mgr.Config.Theme).Glass) return;
            var img = Glass.Current;
            if (img == null) { frame.Background = Look.B("#1B1B1B", 0.9); return; }
            var br = frame.Background as ImageBrush;
            if (br == null || br.IsFrozen) frame.Background = br = new ImageBrush { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
            double sx = img.PixelWidth / SystemParameters.VirtualScreenWidth, sy = img.PixelHeight / SystemParameters.VirtualScreenHeight;
            var part = new Rect((Left - SystemParameters.VirtualScreenLeft) * sx, (Top - SystemParameters.VirtualScreenTop) * sy, Width * sx, Height * sy);
            if (br.Viewbox != part) br.Viewbox = part;
            if (br.ImageSource != img) br.ImageSource = img;
        }

        public void ApplyLook()
        {
            var t = Theme.Get(mgr.Config.Theme);
            bool light = mgr.Config.Theme == "Light";
            Resources["Hover"] = Look.B(light ? "#18000000" : t.Glass ? "#15FFFFFF" : "#22808080");
            Resources["Select"] = Look.B(t.Glass ? "#30FFFFFF" : "#5538BDF8");
            Resources["MenuBack"] = Look.B(t.Glass ? "#202020" : t.Back, 0.96);
            Resources["Edge"] = t.Glass ? Look.FrostEdge() : Look.B(t.Muted, 0.3);
            Resources["Sizes"] = Cfg.HideSizes ? Visibility.Collapsed : Visibility.Visible;
            Resources["Text"] = Look.B(t.Text); Resources["Muted"] = Look.B(t.Muted);
            frame.CornerRadius = new CornerRadius(t.Glass ? 10 : 12);
            tint.CornerRadius = grain.CornerRadius = new CornerRadius(t.Glass ? 9 : 11);
            tint.Background = t.Glass ? Look.B(t.Back, Math.Max(0, Math.Min(1, mgr.Config.GlassTint))) : null;
            grain.Background = t.Glass ? Glass.Grain : null;
            if (t.Glass) AimGlass(); else frame.Background = Look.B(t.Back, Math.Max(0.2, Math.Min(1, mgr.Config.Opacity)));
            frame.BorderBrush = t.Glass ? Look.FrostEdge() : Look.B(Cfg.Color, 0.35);
            FontFamily = new FontFamily(t.Glass ? "Segoe UI Variable Text, Segoe UI" : "Segoe UI");
            stripe.Background = Look.B(Cfg.Color, t.Glass ? 0.75 : 1);
            title.Text = Cfg.Title; title.ToolTip = Cfg.Title; title.Foreground = Look.B(t.Text); Title = Cfg.Title;
            count.Foreground = empty.Foreground = hint.Foreground = Look.B(t.Muted);
            search.Background = t.Glass ? Look.B("#000000", 0.3) : Look.B(t.Muted, 0.12); search.BorderBrush = t.Glass ? Look.FrostEdge() : Look.B(t.Muted, 0.3);
            search.Foreground = search.CaretBrush = Look.B(t.Text);
            lockBtn.Content = Cfg.Locked ? "\uE72E" : "\uE785"; lockBtn.ToolTip = Cfg.Locked ? "Unlock position" : "Lock position";
            pinBtn.Content = Cfg.Pinned ? "\uE77A" : "\uE718"; pinBtn.ToolTip = Cfg.Pinned ? "Stop keeping on top" : "Keep on top of other windows";
            list.ItemTemplate = (DataTemplate)Resources[Cfg.Grid ? "Tile" : "Row"];
            if (Flow != null) Flow.Tile = Cfg.Grid;
            if (Cfg.HideTools) search.Text = ""; // never leave an invisible filter on
            sbox.Visibility = lockBtn.Visibility = pinBtn.Visibility = Cfg.HideTools ? Visibility.Collapsed : Visibility.Visible;
            grip.Visibility = Cfg.Rolled || Cfg.Locked ? Visibility.Collapsed : Visibility.Visible;
            list.Visibility = Cfg.Rolled ? Visibility.Collapsed : Visibility.Visible;
            Height = Cfg.Rolled ? HeaderH + 2 : Cfg.H;
            Topmost = Cfg.Pinned;
            UpdateEmpty();
        }

        public void SetItems(List<Item> items)
        {
            IEnumerable<Item> q;
            var byName = StringComparer.CurrentCultureIgnoreCase;
            // Keep the objects of unchanged files, so selection, icons and scroll position stay put.
            var known = all.ToDictionary(i => i.FullPath, StringComparer.OrdinalIgnoreCase);
            items = items.Select(i => { Item o; return known.TryGetValue(i.FullPath, out o) && o.Name == i.Name && o.Modified == i.Modified && o.Size == i.Size && o.Attr == i.Attr ? o : i; }).ToList();
            if (Cfg.Sort == "manual")
            {
                var place = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (string p in Cfg.Order) place[p] = place.Count;
                q = items.OrderBy(i => place.ContainsKey(i.FullPath) ? place[i.FullPath] : int.MaxValue).ThenBy(i => i.Name, byName);
            }
            else if (Cfg.Sort == "newest") q = items.OrderByDescending(i => i.Modified);
            else if (Cfg.Sort == "size") q = items.OrderByDescending(i => i.Size);
            else if (Cfg.Sort == "type") q = items.OrderBy(i => Path.GetExtension(i.FullPath), byName).ThenBy(i => i.Name, byName);
            else q = items.OrderBy(i => i.IsDir ? 0 : 1).ThenBy(i => i.Name, byName);
            all = q.ToList();
            Filter();
        }

        void Filter()
        {
            var keep = new HashSet<string>(Selected().Select(i => i.FullPath), StringComparer.OrdinalIgnoreCase);
            var want = all.Where(i => i.Name.IndexOf(search.Text, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            var wanted = new HashSet<Item>(want);
            for (int i = Items.Count - 1; i >= 0; i--) if (!wanted.Contains(Items[i])) Items.RemoveAt(i);
            for (int i = 0; i < want.Count; i++)
            {
                if (i < Items.Count && Items[i] == want[i]) continue;
                int at = Items.IndexOf(want[i]);
                if (at >= 0) Items.Move(at, i); else Items.Insert(i, want[i]);
            }
            foreach (var i in want) if (keep.Contains(i.FullPath) && !list.SelectedItems.Contains(i)) list.SelectedItems.Add(i);
            count.Text = Items.Count.ToString();
            UpdateEmpty();
        }

        public void SetSearch(string s) { search.Text = s; }
        void UpdateEmpty()
        {
            empty.Text = search.Text != "" ? "no matches" : "empty";
            empty.Visibility = Items.Count == 0 && !Cfg.Rolled ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // ------------------------------------------------------------------ everything together
    public class Manager
    {
        public readonly Config Config;
        public readonly string[] Folders;     // Folders[0] is the user's own desktop, the last one is Links
        public readonly string Links;         // shortcuts to things dropped in from other places
        public readonly List<BoxWindow> Windows = new List<BoxWindow>();
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        SettingsWindow settings;
        public bool Hidden;
        int presenting;

        public Manager(Config c, string[] folders)
        {
            Links = Path.Combine(Path.GetDirectoryName(c.FilePath), "Shortcuts"); Directory.CreateDirectory(Links);
            Config = c; Folders = folders.Concat(new[] { Links }).ToArray();
            timer.Tick += delegate { timer.Stop(); Refresh(); };
            Glass.Changed += delegate
            {
                if (Interlocked.Exchange(ref presenting, 1) == 1) return; // the UI is still busy: it will show the newest picture
                timer.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
                {
                    Interlocked.Exchange(ref presenting, 0);
                    if (Glass.Present()) foreach (var w in Windows) w.AimGlass();
                }));
            };
        }

        public void Start()
        {
            Place();
            Rebuild();
            foreach (string f in Folders)
            {
                var w = new FileSystemWatcher(f);
                w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size;
                FileSystemEventHandler h = delegate { Poke(); };
                w.Created += h; w.Deleted += h; w.Changed += h;
                w.Renamed += delegate(object s, RenamedEventArgs e) { timer.Dispatcher.BeginInvoke(new Action(delegate { Renamed(e.OldFullPath, e.FullPath); })); };
                w.Error += delegate { Poke(); };
                w.EnableRaisingEvents = true;
                watchers.Add(w);
            }
        }

        void Poke() { timer.Dispatcher.BeginInvoke(new Action(delegate { timer.Stop(); timer.Start(); })); }

        void Renamed(string from, string to)
        {
            var a = Config.Assignments.FirstOrDefault(x => Config.Same(x.Path, from));
            if (a != null) { Config.Assignments.RemoveAll(x => x != a && Config.Same(x.Path, to)); a.Path = to; Save(); }
            foreach (var b in Config.Boxes) { int n = b.Order.FindIndex(p => Config.Same(p, from)); if (n >= 0) { b.Order.RemoveAll(p => Config.Same(p, to)); b.Order[b.Order.FindIndex(p => Config.Same(p, from))] = to; Save(); } }
            if (Config.Removed.RemoveAll(p => Config.Same(p, from)) > 0) { Config.Removed.Add(to); Save(); }
            Poke();
        }

        // Gives new boxes a free spot and rescues boxes left on a disconnected monitor.
        public void Place()
        {
            var area = SystemParameters.WorkArea;
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            foreach (var b in Config.Boxes)
            {
                bool lost = double.IsNaN(b.X) || double.IsNaN(b.Y) || !screen.Contains(new Point(b.X + 40, b.Y + 15));
                if (!lost) continue;
                b.X = double.NaN;
                bool done = false;
                for (double x = area.Right - b.W - 16; x >= area.Left && !done; x -= b.W + 12)
                    for (double y = area.Top + 16; y + b.H <= area.Bottom && !done; y += b.H + 12)
                    {
                        var r = new Rect(x, y, b.W, b.H);
                        if (Config.Boxes.Any(o => o != b && !double.IsNaN(o.X) && r.IntersectsWith(new Rect(o.X, o.Y, o.W, o.H)))) continue;
                        b.X = x; b.Y = y; done = true;
                    }
                if (!done) { int n = Config.Boxes.IndexOf(b); b.X = area.Left + 30 + n * 28; b.Y = area.Top + 30 + n * 28; }
            }
        }

        public void Rebuild()
        {
            foreach (var w in Windows) w.Close();
            Windows.Clear();
            foreach (var b in Config.Boxes) Windows.Add(new BoxWindow(this, b));
            Refresh();
            if (!Hidden) foreach (var w in Windows) w.Show();
            UpdateGlass();
        }

        void UpdateGlass() { Glass.SetActive(!Hidden && Theme.Get(Config.Theme).Glass); }

        public void Refresh()
        {
            var groups = Config.Boxes.ToDictionary(b => b.Id, b => new List<Item>());
            foreach (string dir in Folders)
            {
                FileSystemInfo[] entries;
                try { entries = new DirectoryInfo(dir).GetFileSystemInfos(); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                foreach (var f in entries)
                {
                    try
                    {
                        if ((f.Attributes & FileAttributes.Hidden) != 0) continue;
                        var i = Item.From(f);
                        if (Config.IsRemoved(i.FullPath)) continue;
                        groups[Config.BoxFor(i.FullPath, i.IsDir).Id].Add(i);
                        Icons.Request(i);
                    }
                    catch (IOException) { /* vanished while listing */ }
                }
            }
            foreach (var w in Windows) w.SetItems(groups[w.Cfg.Id]);
        }

        const double BoxGap = 12;

        // A box dropped on, or close to, another one goes to the nearest free side of it, with edges
        // lined up when they are roughly level. Null: no box is near, or there is no free side.
        public static Point? Beside(Rect me, List<Rect> others, Rect area)
        {
            const double reach = 30;
            if (!others.Any(o => { var r = o; r.Inflate(reach, reach); return r.IntersectsWith(me); })) return null;
            Point? best = null; double least = double.MaxValue;
            Action<double, double, double> consider = delegate(double x, double y, double cost)
            {
                if (cost >= least || x < area.Left || y < area.Top || x + me.Width > area.Right || y + me.Height > area.Bottom) return;
                foreach (var o in others)
                    if (x < o.Right + BoxGap && x + me.Width + BoxGap > o.Left && y < o.Bottom + BoxGap && y + me.Height + BoxGap > o.Top) return;
                least = cost; best = new Point(x, y);
            };
            const double unaligned = 75; // how much further a lined up place may be
            foreach (var o in others)
            {
                foreach (double x in new[] { o.Right + BoxGap, o.Left - BoxGap - me.Width })
                {
                    double push = Math.Abs(x - me.X);
                    if (me.Y < o.Bottom && me.Bottom > o.Top) consider(x, me.Y, push + unaligned);
                    foreach (var a in others) foreach (double y in new[] { a.Top, a.Bottom - me.Height, a.Bottom + BoxGap, a.Top - BoxGap - me.Height })
                        if (y < o.Bottom && y + me.Height > o.Top) consider(x, y, push + Math.Abs(y - me.Y) / 2 + (y == a.Top ? 0 : 12)); // level tops look best
                }
                foreach (double y in new[] { o.Bottom + BoxGap, o.Top - BoxGap - me.Height })
                {
                    double push = Math.Abs(y - me.Y);
                    if (me.X < o.Right && me.Right > o.Left) consider(me.X, y, push + unaligned);
                    foreach (var a in others) foreach (double x in new[] { a.Left, a.Right - me.Width, a.Right + BoxGap, a.Left - BoxGap - me.Width })
                        if (x < o.Right && x + me.Width > o.Left) consider(x, y, push + Math.Abs(x - me.X) / 2 + (x == a.Left ? 0 : 12));
                }
            }
            return best;
        }

        // Where a box that was just dropped should go.
        public Point Snap(BoxWindow w)
        {
            const double near = 14, gap = BoxGap;
            var me = new Rect(w.Left, w.Top, w.Width, w.Height);
            var dev = PresentationSource.FromVisual(w).CompositionTarget;
            var mid = dev.TransformToDevice.Transform(new Point(me.X + me.Width / 2, me.Y + me.Height / 2));
            var wa = WF.Screen.FromPoint(new System.Drawing.Point((int)mid.X, (int)mid.Y)).WorkingArea;
            var area = new Rect(dev.TransformFromDevice.Transform(new Point(wa.Left, wa.Top)), dev.TransformFromDevice.Transform(new Point(wa.Right, wa.Bottom)));
            var beside = Beside(me, Windows.Where(o => o != w).Select(o => new Rect(o.Left, o.Top, o.Width, o.Height)).ToList(), area);
            if (beside != null) return beside.Value;
            double x = w.Left, y = w.Top, bx = near, by = near;
            Action<double> tx = delegate(double v) { if (Math.Abs(v - w.Left) < bx) { bx = Math.Abs(v - w.Left); x = v; } };
            Action<double> ty = delegate(double v) { if (Math.Abs(v - w.Top) < by) { by = Math.Abs(v - w.Top); y = v; } };
            foreach (var o in Windows)
            {
                if (o == w) continue;
                tx(o.Left); tx(o.Left + o.Width + gap); tx(o.Left - w.Width - gap);
                ty(o.Top); ty(o.Top + o.Height + gap); ty(o.Top - w.Height - gap);
            }
            return new Point(x, y);
        }

        public void Save() { Try("save the settings", delegate { Config.Save(); }); }

        static bool Try(string what, Action act)
        {
            try { act(); return true; }
            catch (OperationCanceledException) { return false; }
            catch (Exception ex)
            {
                MessageBox.Show("Could not " + what + ".\n\n" + ex.Message, "DesktopBoxes", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        public void Open(string path)
        {
            Try("open this item", delegate { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) }); });
        }
        public void Reveal(string path)
        {
            // For something dropped in from another place, show the real thing.
            if (Config.Same(Path.GetDirectoryName(path), Links)) path = Shortcut.Target(path) ?? path;
            Try("open File Explorer", delegate { Process.Start("explorer.exe", "/select,\"" + path + "\""); });
        }

        public void AssignTo(BoxConfig b, IEnumerable<string> paths)
        { foreach (string p in paths) Config.Assign(p, b.Id); Save(); Refresh(); }

        // Items dragged in from another box.
        public void Adopt(BoxConfig b, IEnumerable<string> paths) { AssignTo(b, paths.ToList()); }

        public void Unassign(IEnumerable<string> paths)
        { foreach (string p in paths) Config.Assignments.RemoveAll(x => Config.Same(x.Path, p)); Save(); Refresh(); }

        // Only hides items from the boxes. The chosen box is remembered for "Put back".
        public void Remove(IEnumerable<string> paths)
        { foreach (string p in paths) if (!Config.IsRemoved(p)) Config.Removed.Add(p); Save(); Refresh(); }

        public void PutBack(IEnumerable<string> paths)
        { foreach (string p in paths) Config.Removed.RemoveAll(x => Config.Same(x, p)); Save(); Refresh(); }

        public List<string> RemovedItems()
        { return Config.Removed.Where(p => File.Exists(p) || Directory.Exists(p)).OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToList(); }

        public void DropInto(BoxConfig b, string[] files)
        {
            var show = new List<string>();
            foreach (string f in files)
            {
                string src = f.Length > 3 ? f.TrimEnd('\\') : f; // "F:\" is a whole drive
                if (Folders.Any(d => Config.Same(d.TrimEnd('\\'), Path.GetDirectoryName(src)))) { show.Add(src); continue; }
                // From anywhere else: the original stays where it is and the box gets a shortcut to it.
                bool isLink = !Directory.Exists(src) && Item.HidesExtension(src);
                string old = isLink ? null : Directory.GetFiles(Links, "*.lnk").FirstOrDefault(l => Config.Same(Shortcut.Target(l), src));
                if (old != null) { show.Add(old); continue; } // added before
                string name = Path.GetFileName(src);
                if (string.IsNullOrEmpty(name)) name = src.Length > 1 && src[1] == ':' ? "Drive " + src[0] : "Drive";
                else if (!isLink && !Directory.Exists(src) && Path.GetExtension(src).ToLowerInvariant() == ".exe") name = Path.GetFileNameWithoutExtension(src);
                string dest = FreeName(Links, isLink ? name : name + ".lnk");
                bool ok = Try("add this item", delegate { if (isLink) File.Copy(src, dest); else Shortcut.Create(dest, src); });
                if (ok) show.Add(dest);
            }
            if (show.Count > 0) AssignTo(b, show);
        }

        public static string FreeName(string dir, string name)
        {
            string p = Path.Combine(dir, name);
            for (int n = 2; File.Exists(p) || Directory.Exists(p); n++)
                p = Path.Combine(dir, Path.GetFileNameWithoutExtension(name) + " (" + n + ")" + Path.GetExtension(name));
            return p;
        }

        public void Rename(Item i)
        {
            string typed = Prompt.Ask("Rename", "New name:", i.Name);
            if (typed != null) RenameTo(i, typed);
        }

        public bool RenameTo(Item i, string typed)
        {
            typed = typed.Trim();
            if (typed == "" || typed == i.Name) return false;
            return Try("rename this item", delegate
            {
                if (typed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new IOException("A name can't contain any of these: \\ / : * ? \" < > |");
                string name = !i.IsDir && Item.HidesExtension(i.FullPath) ? typed + Path.GetExtension(i.FullPath) : typed;
                string dest = Path.Combine(Path.GetDirectoryName(i.FullPath), name);
                if (!Config.Same(dest, i.FullPath) && (File.Exists(dest) || Directory.Exists(dest))) throw new IOException("That name is already used.");
                if (i.IsDir) Directory.Move(i.FullPath, dest); else File.Move(i.FullPath, dest);
                Renamed(i.FullPath, dest);
            });
        }

        public void Recycle(List<Item> items)
        {
            string what = items.Count == 1 ? "\"" + items[0].Name + "\"" : items.Count + " items";
            if (MessageBox.Show("Move " + what + " to the Recycle Bin?", "DesktopBoxes", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            foreach (var i in items)
            {
                bool ok = Try("delete this item", delegate
                {
                    if (i.IsDir) VB.FileSystem.DeleteDirectory(i.FullPath, VB.UIOption.OnlyErrorDialogs, VB.RecycleOption.SendToRecycleBin);
                    else VB.FileSystem.DeleteFile(i.FullPath, VB.UIOption.OnlyErrorDialogs, VB.RecycleOption.SendToRecycleBin);
                });
                if (!ok) break;
            }
            Poke();
        }

        public void ToggleHidden()
        {
            Hidden = !Hidden;
            foreach (var w in Windows) if (Hidden) w.Hide(); else w.Show();
            UpdateGlass();
        }

        public void OpenSettings()
        {
            if (settings == null) { settings = new SettingsWindow(this); settings.Closed += delegate { settings = null; }; settings.Show(); }
            settings.Activate();
        }

        public void ApplyLook() { foreach (var w in Windows) w.ApplyLook(); UpdateGlass(); }
    }

    // ------------------------------------------------------------------ dialogs
    static class Prompt
    {
        public static string Ask(string title, string label, string value)
        {
            var w = new Window { Title = title, Width = 380, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true };
            var p = new StackPanel { Margin = new Thickness(16) };
            var t = new TextBox { Text = value, Padding = new Thickness(4), Margin = new Thickness(0, 6, 0, 12) };
            var ok = new Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(4) };
            var no = new Button { Content = "Cancel", IsCancel = true, Width = 80, Padding = new Thickness(4) };
            ok.Click += delegate { w.DialogResult = true; };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            row.Children.Add(ok); row.Children.Add(no);
            p.Children.Add(new TextBlock { Text = label }); p.Children.Add(t); p.Children.Add(row);
            w.Content = p;
            w.Loaded += delegate { t.Focus(); int dot = value.LastIndexOf('.'); t.Select(0, dot > 0 ? dot : value.Length); };
            return w.ShowDialog() == true ? t.Text : null;
        }
    }

    public class SettingsWindow : Window
    {
        readonly Manager mgr;
        readonly ListBox boxes = new ListBox { MinHeight = 210 };
        readonly TextBox name = new TextBox(), types = new TextBox { TextWrapping = TextWrapping.Wrap, Height = 74, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, color = new TextBox();
        bool loading;

        public SettingsWindow(Manager m)
        {
            mgr = m;
            Title = "DesktopBoxes settings"; Width = 620; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
            var root = new StackPanel { Margin = new Thickness(18) };
            Content = root;

            root.Children.Add(Head("Boxes"));
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            root.Children.Add(g);
            var left = new StackPanel(); g.Children.Add(left);
            left.Children.Add(boxes);
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            row.Children.Add(Btn("Add", delegate
            {
                var b = new BoxConfig(); mgr.Config.Boxes.Add(b); mgr.Place(); Changed(b, true);
            }));
            row.Children.Add(Btn("Remove", delegate
            {
                var b = Current();
                if (b == null || mgr.Config.Boxes.Count == 1) return;
                if (MessageBox.Show(this, "Remove the box \"" + b.Title + "\"?\n\nYour files are not touched. They will appear in another box.", "DesktopBoxes", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                mgr.Config.Boxes.Remove(b); mgr.Config.Assignments.RemoveAll(a => a.BoxId == b.Id); Changed(mgr.Config.Boxes[0], true);
            }));
            left.Children.Add(row);

            var right = new StackPanel { Margin = new Thickness(16, 0, 0, 0) }; Grid.SetColumn(right, 1); g.Children.Add(right);
            right.Children.Add(new TextBlock { Text = "Name" }); right.Children.Add(name);
            right.Children.Add(new TextBlock { Text = "File types (for example: pdf, docx)", Margin = new Thickness(0, 8, 0, 0) }); right.Children.Add(types);
            right.Children.Add(new TextBlock { Text = "Use \"folder\" for folders and * for everything that has no other box. If two boxes list the same type, the first box gets it.", TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Foreground = Brushes.DimGray, Margin = new Thickness(0, 3, 0, 0) });
            right.Children.Add(new TextBlock { Text = "Color (#RRGGBB)", Margin = new Thickness(0, 8, 0, 0) }); right.Children.Add(color);
            var apply = Btn("Apply to this box", ApplyBox); apply.HorizontalAlignment = HorizontalAlignment.Left; apply.Margin = new Thickness(0, 10, 0, 0); right.Children.Add(apply);

            root.Children.Add(Head("Look"));
            var look = new StackPanel { Orientation = Orientation.Horizontal }; root.Children.Add(look);
            look.Children.Add(new TextBlock { Text = "Theme", VerticalAlignment = VerticalAlignment.Center });
            var theme = new ComboBox { ItemsSource = Theme.All.Keys.ToList(), SelectedItem = mgr.Config.Theme, Width = 110, Margin = new Thickness(8, 0, 24, 0) };
            Slider op = null;
            look.Children.Add(theme);
            look.Children.Add(new TextBlock { Text = "Solid background", VerticalAlignment = VerticalAlignment.Center });
            Func<bool> glass = delegate { return Theme.Get(mgr.Config.Theme).Glass; };
            op = new Slider { Minimum = 0, Maximum = 1, Value = glass() ? mgr.Config.GlassTint : mgr.Config.Opacity, Width = 190, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            op.ValueChanged += delegate { if (glass()) mgr.Config.GlassTint = op.Value; else mgr.Config.Opacity = op.Value; mgr.ApplyLook(); };
            theme.SelectionChanged += delegate
            {
                mgr.Config.Theme = (string)theme.SelectedItem;
                op.Value = glass() ? mgr.Config.GlassTint : mgr.Config.Opacity;
                mgr.ApplyLook(); mgr.Save();
            };
            look.Children.Add(op);

            root.Children.Add(Head("Windows"));
            var hide = new CheckBox { Content = "Hide the normal desktop icons while DesktopBoxes is running", IsChecked = mgr.Config.HideDesktopIcons, Margin = new Thickness(0, 0, 0, 6) };
            hide.Click += delegate { mgr.Config.HideDesktopIcons = hide.IsChecked == true; Native.ShowDesktopIcons(!mgr.Config.HideDesktopIcons); mgr.Save(); };
            root.Children.Add(hide);
            var auto = new CheckBox { Content = "Start DesktopBoxes when I sign in", IsChecked = Program.AutoStart };
            auto.Click += delegate { Program.AutoStart = auto.IsChecked == true; };
            root.Children.Add(auto);
            var close = Btn("Close", Close); close.HorizontalAlignment = HorizontalAlignment.Right; close.IsCancel = true; root.Children.Add(close);

            foreach (var t in new[] { name, types, color }) { t.Padding = new Thickness(4); t.Margin = new Thickness(0, 3, 0, 0); }
            boxes.SelectionChanged += delegate { if (!loading) ShowBox(); };
            Closed += delegate { mgr.Save(); };
            Fill(mgr.Config.Boxes[0]);
        }

        static TextBlock Head(string s) { return new TextBlock { Text = s, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 8) }; }
        static Button Btn(string s, Action act)
        {
            var b = new Button { Content = s, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 6, 0) };
            b.Click += delegate { act(); }; return b;
        }
        BoxConfig Current() { return boxes.SelectedIndex < 0 ? null : mgr.Config.Boxes[boxes.SelectedIndex]; }

        void Fill(BoxConfig select)
        {
            loading = true;
            boxes.ItemsSource = mgr.Config.Boxes.Select(b => new TextBlock { Text = b.Title }).ToList();
            boxes.SelectedIndex = mgr.Config.Boxes.IndexOf(select);
            loading = false;
            ShowBox();
        }
        void ShowBox() { var b = Current(); if (b != null) { name.Text = b.Title; types.Text = b.Types; color.Text = b.Color; } }
        void Changed(BoxConfig select, bool rebuild)
        {
            if (rebuild) mgr.Rebuild(); else { mgr.ApplyLook(); mgr.Refresh(); }
            mgr.Save(); Fill(select);
        }
        void ApplyBox()
        {
            var b = Current(); if (b == null) return;
            try { ColorConverter.ConvertFromString(color.Text.Trim()); }
            catch (FormatException) { MessageBox.Show(this, "The color should look like #38BDF8.", "DesktopBoxes"); return; }
            b.Title = name.Text.Trim() == "" ? "Box" : name.Text.Trim(); b.Types = types.Text; b.Color = color.Text.Trim();
            Changed(b, false);
        }
    }

    // ------------------------------------------------------------------ start
    public static class Program
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool AutoStart
        {
            get { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("DesktopBoxes") != null; }
            set
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("DesktopBoxes", "\"" + typeof(Program).Assembly.Location + "\"");
                    else k.DeleteValue("DesktopBoxes", false);
            }
        }

        [STAThread]
        public static void Main()
        {
            bool first;
            using (new Mutex(true, "Local\\DesktopBoxes.Personal", out first))
            {
                if (!first) { MessageBox.Show("DesktopBoxes is already running. Look for its icon near the clock.", "DesktopBoxes"); return; }
                Run();
            }
        }

        // A settings.xml next to the exe is used if there is one (portable). Otherwise AppData, so the exe can sit anywhere.
        static string SettingsPath()
        {
            string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.xml");
            if (File.Exists(beside)) return beside;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopBoxes");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "settings.xml");
        }

        static void Run()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var cfg = Config.Load(SettingsPath());
            var dirs = new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }
                .Select(f => Environment.GetFolderPath(f)).Where(Directory.Exists).Distinct().ToArray();
            var mgr = new Manager(cfg, dirs);
            AppDomain.CurrentDomain.UnhandledException += delegate { if (cfg.HideDesktopIcons) Native.ShowDesktopIcons(true); };
            app.SessionEnding += delegate { mgr.Save(); };
            mgr.Start();
            mgr.Save();
            if (cfg.HideDesktopIcons) Native.ShowDesktopIcons(false);

            // Hidden window: receives Ctrl+Alt+Z and "Explorer restarted".
            var src = new HwndSource(new HwndSourceParameters("DesktopBoxes.Messages") { Width = 0, Height = 0, WindowStyle = 0 });
            uint restarted = Native.RegisterWindowMessage("TaskbarCreated");
            src.AddHook(delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
            {
                if (msg == 0x312) mgr.ToggleHidden();
                else if ((uint)msg == restarted && cfg.HideDesktopIcons) Native.ShowDesktopIcons(false);
                return IntPtr.Zero;
            });
            Native.RegisterHotKey(src.Handle, 1, 0x4003, 0x5A);

            var menu = new WF.ContextMenuStrip();
            menu.Items.Add("Show / hide boxes (Ctrl+Alt+Z)", null, delegate { mgr.ToggleHidden(); });
            menu.Items.Add("Refresh", null, delegate { mgr.Refresh(); });
            menu.Items.Add("Settings...", null, delegate { mgr.OpenSettings(); });
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { app.Shutdown(); });
            using (var icon = MakeIcon())
            using (var tray = new WF.NotifyIcon { Icon = icon, Text = "DesktopBoxes", ContextMenuStrip = menu, Visible = true })
            {
                tray.DoubleClick += delegate { mgr.OpenSettings(); };
                app.Run();
                tray.Visible = false;
            }
            Native.UnregisterHotKey(src.Handle, 1);
            if (cfg.HideDesktopIcons) Native.ShowDesktopIcons(true);
        }

        static System.Drawing.Icon MakeIcon()
        {
            using (var b = new System.Drawing.Bitmap(32, 32))
            {
                using (var g = System.Drawing.Graphics.FromImage(b))
                {
                    string[] c = { "#38BDF8", "#F472B6", "#34D399", "#FBBF24" };
                    for (int i = 0; i < 4; i++)
                        using (var br = new System.Drawing.SolidBrush(System.Drawing.ColorTranslator.FromHtml(c[i])))
                            g.FillRectangle(br, 3 + (i % 2) * 14, 3 + (i / 2) * 14, 12, 12);
                }
                return System.Drawing.Icon.FromHandle(b.GetHicon());
            }
        }
    }
}

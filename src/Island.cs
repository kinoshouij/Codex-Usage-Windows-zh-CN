using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
namespace CodexUsage;

public partial class MainWindow
{
    private Point? compactPosition;
    private readonly DispatcherTimer screenTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Bounds rect);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder text, int length);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out Bounds rect, int size);
    [StructLayout(LayoutKind.Sequential)] struct Bounds { public int L,T,R,B; }
    private bool Fullscreen()
    {
        var h=GetForegroundWindow();
        var self=new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if(h==IntPtr.Zero || h==self || h==GetShellWindow()) return false;
        var area=Forms.Screen.FromHandle(self).Bounds;
        if(DwmGetWindowAttribute(h,9,out var r,16)!=0 && !GetWindowRect(h,out r)) return false;
        if(r.L>area.Left || r.T>area.Top || r.R<area.Right || r.B<area.Bottom) return false;
        var name=new System.Text.StringBuilder(128);
        GetClassName(h,name,name.Capacity);
        return name.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }
    private void UpdatePin(bool? fullscreen=null)
    {
        bool watch=IsVisible && settings.Pinned && settings.YieldFullscreen && !closing;
        screenTimer.IsEnabled=watch && smokeOutput==null;
        bool pin=settings.Pinned && !(watch && (fullscreen ?? Fullscreen()));
        if(Topmost!=pin) Topmost=pin;
    }
    private void ToggleSettings(object sender,RoutedEventArgs e)
    {
        Preferences.Visibility=Preferences.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        SettingsToggle.Content=Preferences.Visibility==Visibility.Visible?"收起设置":"外观与设置";
        UpdateLayout(); KeepVisible();
    }
    private static Color ParseColor(string? s,string fallback)
    {
        if(s?.Length!=7 || s[0]!='#' || !uint.TryParse(s.AsSpan(1),System.Globalization.NumberStyles.HexNumber,null,out _)) s=fallback;
        return (Color)ColorConverter.ConvertFromString(s);
    }
    private Color[] Palette() => [ParseColor(settings.PrimaryColor,"#65E6B4"),ParseColor(settings.WeeklyColor,"#BFA1FF"),ParseColor(settings.WarnColor,"#FFB34A"),ParseColor(settings.EmptyColor,"#FF485A")];
    private Color Tone(int level,bool weekly)
    {
        var colors=Palette();
        if(level>10) return colors[weekly?1:0];
        byte Mix(byte a,byte b)=>(byte)Math.Round(a+(b-a)*Math.Clamp(level,0,10)/10d);
        var a=colors[3];var b=colors[2];
        return Color.FromRgb(Mix(a.R,b.R),Mix(a.G,b.G),Mix(a.B,b.B));
    }
    private void Swatches()
    {
        Button[] buttons=[PrimarySwatch,WeeklySwatch,WarnSwatch,EmptySwatch];
        string[] labels=["常规","每周","10%","0%"];
        var colors=Palette();
        for(int i=0;i<4;i++){
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            row.Children.Add(new System.Windows.Shapes.Ellipse{Width=12,Height=12,Fill=new SolidColorBrush(colors[i]),Margin=new Thickness(0,0,5,0)});
            row.Children.Add(new TextBlock{Text=labels[i],FontSize=12});
            buttons[i].Content=row; buttons[i].ToolTip=colors[i].ToString();
        }
    }
    private void PickColor(object sender,RoutedEventArgs e)
    {
        int i=int.Parse((string)((Button)sender).Tag);
        var c=Palette()[i];
        using var dialog=new Forms.ColorDialog{FullOpen=true,Color=Drawing.Color.FromArgb(c.R,c.G,c.B)};
        if(dialog.ShowDialog(new DialogOwner(new System.Windows.Interop.WindowInteropHelper(this).Handle))!=Forms.DialogResult.OK)return;
        SetColor(i,$"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
    }
    private record DialogOwner(IntPtr Handle):Forms.IWin32Window;
    private void SetColor(int i,string hex)
    {
        settings=i switch{0=>settings with{PrimaryColor=hex},1=>settings with{WeeklyColor=hex},2=>settings with{WarnColor=hex},_=>settings with{EmptyColor=hex}};
        Swatches(); TrySaveSettings(); Render();
    }
    private static Grid Ring(int level, SolidColorBrush color,double size)
    {
        var g=new Grid{Width=size,Height=size,HorizontalAlignment=HorizontalAlignment.Left};
        var track=new System.Windows.Shapes.Ellipse{Stroke=Brush("#38383D"),StrokeThickness=2.4};
        g.Children.Add(track);
        if(level>=100)track.Stroke=color;
        else if(level>0){
            double mid=size/2,r=mid-1.2,a=level*Math.PI/50;
            var fig=new PathFigure{StartPoint=new Point(mid,1.2)};
            fig.Segments.Add(new ArcSegment(new Point(mid+r*Math.Sin(a),mid-r*Math.Cos(a)),new Size(r,r),0,level>50,SweepDirection.Clockwise,true));
            g.Children.Add(new System.Windows.Shapes.Path{Data=new PathGeometry([fig]),Stroke=color,StrokeThickness=2.4,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
        }
        g.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse("M 0,0 L 3,3 0,6 M 4.5,6 L 9,6"),Stroke=level<=10?color:Brush("#FFFFFF"),StrokeThickness=1.4,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
        return g;
    }
    private static string ShortTime(long? at)
    {
        if(!at.HasValue)return "—";
        var seconds=at.Value-DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if(seconds<=0)return "待刷新";
        var d=TimeSpan.FromSeconds(seconds);
        return d.TotalDays>=1?$"{d.Days}天{d.Hours}时":$"{d.Hours:00}:{d.Minutes:00}";
    }
    private void DrawMini(LimitWindow? w,bool stale)
    {
        int n=w?.Remaining??100;
        var ink=new SolidColorBrush(Tone(n,w?.Seconds>=518400));
        MiniRing.Content=Ring(n,ink,22);
        Percent.Foreground=n<=10?ink:Brush("#FFFFFF");
        Countdown.Text=w==null?"Codex":(stale?"! ":"")+ShortTime(w.ResetAt);
        Countdown.FontSize=Countdown.Text.Length>5?11:13;
    }
    private Grid QuotaRow(LimitWindow w,bool selected)
    {
        var row=new Grid();
        foreach(var width in new[]{39,0,60,76}) row.ColumnDefinitions.Add(new ColumnDefinition{Width=width==0?new GridLength(1,GridUnitType.Star):new GridLength(width)});
        var color=new SolidColorBrush(Tone(w.Remaining,w.Seconds>=518400));
        row.Children.Add(Ring(w.Remaining,color,28));
        var title=w.Name.Replace("Codex · ","");
        void Add(int col,string text,double size,Brush ink,HorizontalAlignment align){
            var label=new TextBlock{Text=text,Foreground=ink,FontSize=size,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=align,TextTrimming=TextTrimming.CharacterEllipsis};
            Grid.SetColumn(label,col); row.Children.Add(label);
        }
        Add(1,title,13,selected?color:Brush("#E1E1E4"),HorizontalAlignment.Left);
        Add(2,w.Remaining+"%",17,w.Remaining<=10?color:Brush("#FFFFFF"),HorizontalAlignment.Center);
        var sep=new Border{Background=Brush("#454549"),Width=1,Height=16,HorizontalAlignment=HorizontalAlignment.Left};
        Grid.SetColumn(sep,3);row.Children.Add(sep);
        Add(3,ShortTime(w.ResetAt),14,Brush("#C3C3CC"),HorizontalAlignment.Right);
        return row;
    }
}

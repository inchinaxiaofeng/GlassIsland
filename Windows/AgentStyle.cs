using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClawdIsland
{
    // Each client keeps the same mark through activity, workspace and unread changes.
    // Original PNGs are embedded as-is. See Assets/README.md for their sources.
    internal sealed class AgentStyle
    {
        static readonly AgentStyle Claude = new AgentStyle(
            "claude", "Claude Code", "AC4320", "FFAC86", "E67B51", "FFF5EE", 26);
        static readonly AgentStyle Codex = new AgentStyle(
            "codex", "Codex", "006D5F", "6FE0C9", "24BB9D", "213B39", 48);
        static readonly AgentStyle Antigravity = new AgentStyle(
            "antigravity", "Antigravity", "145CB8", "85C5FF", "409DFB", "F4F9FF", 28);
        static readonly AgentStyle Other = new AgentStyle(
            "other", "Agent", "4A5263", "CFD4E2", "8994A8", "505B71", 0);

        internal static AgentStyle For(string source)
        {
            switch (source)
            {
                case "claude": return Claude;
                case "codex": return Codex;
                case "antigravity": return Antigravity;
                default: return Other;
            }
        }

        const double TileSize=32;
        internal readonly string Name;
        readonly string id;
        readonly Brush light, dark, tile;
        readonly BitmapImage icon;
        readonly double iconSize;
        internal readonly Brush Wash, UnreadRim;

        AgentStyle(string key, string name, string lightText, string darkText, string tint, string background, double size)
        {
            id="agent-"+key;
            Name=name;
            light=Art.Brush(lightText);
            dark=Art.Brush(darkText);
            tile=Art.Brush(background);
            UnreadRim=Art.Brush("A8"+tint);
            // Fade the client tint before it reaches the status and action columns.
            var wash=new LinearGradientBrush(Art.Brush("20"+tint).Color,Art.Brush("00"+tint).Color,
                new Point(0,0),new Point(.64,0));
            wash.Freeze();
            Wash=wash;
            iconSize=size;
            if (size==0) return;
            using (var stream=typeof(AgentStyle).Assembly.GetManifestResourceStream("Agents."+key+".png"))
            {
                icon=new BitmapImage();
                icon.BeginInit();
                icon.CacheOption=BitmapCacheOption.OnLoad;
                icon.DecodePixelWidth=192;
                icon.StreamSource=stream;
                icon.EndInit();
                icon.Freeze();
            }
        }

        internal Brush Label(bool isDark) { return isDark ? dark : light; }

        internal Border Mark()
        {
            FrameworkElement symbol;
            if (icon==null) symbol=Art.Icon("terminal",Brushes.White,20,2.5);
            else
            {
                // The Blossom file includes a wide transparent margin. Lay out
                // the full image in the clear space around the tile, without cropping.
                symbol=new Image { Source=icon, Stretch=Stretch.Uniform, Width=iconSize, Height=iconSize,
                    Margin=new Thickness((TileSize-iconSize)/2), IsHitTestVisible=false };
                RenderOptions.SetBitmapScalingMode(symbol,BitmapScalingMode.HighQuality);
            }
            var mark=new Border { Width=TileSize, Height=TileSize, CornerRadius=new CornerRadius(10),
                Background=tile, Child=symbol, Margin=new Thickness(0,2,10,0), VerticalAlignment=VerticalAlignment.Top };
            AutomationProperties.SetAutomationId(mark,id);
            AutomationProperties.SetName(mark,Name);
            return mark;
        }
    }
}

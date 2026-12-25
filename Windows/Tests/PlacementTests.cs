using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using Anchor = ClawdIsland.Desktop.Anchor;

// Compile with Desktop.cs. No real desktop, monitor or user profile is used.
static class PlacementTests
{
    static int count;

    static void Verify(bool ok, string label)
    {
        ++count;
        if (!ok) throw new Exception(label);
    }

    static void CheckBounds(Rect work, double dpi, Size size)
    {
        // A 10 DIP shadow may overlap the edge. The content must stay 7 DIP
        // inside the work area, allowing half a pixel for position rounding.
        var visible = work;
        visible.Inflate(-7 * dpi + 0.50001, -7 * dpi + 0.50001);
        for (int x = 0; x <= 20; ++x)
        for (int y = 0; y <= 20; ++y)
        {
            var proposal = new Rect(work.Left + work.Width * (x * 0.075 - 0.25),
                                    work.Top + work.Height * (y * 0.075 - 0.25),
                                    size.Width * dpi, size.Height * dpi);
            var anchor = Anchor.Drop(proposal, work, dpi, "monitor");
            var frame = anchor.Frame(work, dpi, size.Width, size.Height);
            frame.Inflate(-10 * dpi, -10 * dpi);
            Verify(visible.Contains(frame), String.Format("Clipped content {0} in {1}", frame, visible));
        }
    }

    static void CheckPersistence(Anchor anchor)
    {
        var original = Thread.CurrentThread.CurrentCulture;
        string path = Path.GetTempFileName();
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            anchor.Save(path);
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            var restored = Anchor.Load(path);
            Verify(anchor.Id == restored.Id && anchor.X == restored.X && anchor.Y == restored.Y,
                   "position survives a change in decimal separator");
            File.WriteAllLines(path, new[] { "xyz", "NaN", "1" });
            Verify(Anchor.Load(path).Id == null, "ignore invalid position");
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = original;
            File.Delete(path);
        }
    }

    static void Main()
    {
        var portrait = new Rect(-1152, 512, 1152, 2048);
        var wide = new Rect(0, 63, 2048, 1059);
        var moved = new Rect(2048, -240, 900, 1600);
        var laptop = new Rect(0, 0, 1470, 923);
        Verify(Anchor.Default.Frame(laptop, 1, 196, 58) == new Rect(637, -3, 196, 58), "default top center");
        Verify(Anchor.Default.Frame(portrait, 1, 196, 58) == new Rect(-674, 509, 196, 58), "negative origin");
        Verify(Anchor.Default.Frame(wide, 1.5, 410, 400) == new Rect(716, 58, 615, 600), "taskbar with scaling");

        var pinned = Anchor.Drop(new Rect(-671, 504, 196, 58), portrait, 1, "portrait");
        Verify(pinned.X == 0.5 && pinned.Y == 0, "snap near top center");
        Verify(pinned.Frame(moved, 2, 410, 350) == new Rect(2088, -246, 820, 700), "new origin and scale");
        var edge = Anchor.Drop(new Rect(1750, 1032, 306, 88), wide, 1.5, "wide");
        Verify(edge.X == 1 && edge.Y == 1, "bottom right snap");
        Verify(edge.Frame(laptop, 1, 196, 58) == new Rect(1277, 868, 196, 58), "bottom right after folding");

        var free = Anchor.Drop(new Rect(290, 400, 316, 90), wide, 1, "wide");
        var old = free.Frame(wide, 1, 316, 90);
        Verify(old == new Rect(290, 400, 316, 90), "free placement");
        var bigger = free.Frame(wide, 1, 410, 360);
        Verify(bigger.Top == old.Top && bigger.Left + bigger.Width / 2 == old.Left + old.Width / 2,
               "expand around top center");

        foreach (var work in new[] { portrait, wide, laptop, moved, new Rect(38, 48, 521, 420) })
        foreach (var dpi in new[] { 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0 })
        foreach (var size in new[] { new Size(196, 58), new Size(410, 520), new Size(536, 610) })
            CheckBounds(work, dpi, size);

        CheckPersistence(free);
        Console.WriteLine("Verified " + count + " geometry and persistence assertions.");
    }
}

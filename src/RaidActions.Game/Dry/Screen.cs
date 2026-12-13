using OpenCvSharp;
using RaidActions.Game.Memory;
using RaidActions.Game.Window;

namespace RaidActions.Game.Dry;

/// <summary>What the drivers read from the screen: the targets of the visible views, and overlays of a target on a capture.</summary>
public static class Screen
{
    private static readonly HashSet<string> UpgradeScanKinds = ["powerup-instant", "powerup-dropdown", "powerup-gradation-item", "powerup-instant-continue"];

    /// <summary>The targets of the visible views (the champion screen and any dialog over it), for the current client size.</summary>
    public static List<UiTarget> Targets(LiveGame game, UnityUi ui, UiState s)
    {
        var (w, _) = GameWindow.Find();
        if (w is null || w.NotUsable is not null) return [];
        var visible = s.Active.Where(v => v.Visible).Select(v => v.Name).ToHashSet();
        var result = new List<UiTarget>();
        foreach (var (name, view) in game.Views().Where(v => visible.Contains(v.Name) && !v.Name.EndsWith("NotificationsView", StringComparison.Ordinal)))
        {
            try
            {
                var tree = ui.Read(view, name, w.Client.Width, w.Client.Height);
                result.AddRange(UiTargets.Find(tree, game.Objects));
                // The upgrade screen's instant box, level dropdown and the instant confirmation come from the play scan only (2026-12-03: the gear
                // driver never saw them, so every upgrade went level by level).
                if (name is UiState.PowerUpView || name == PlayTargets.InstantConfirmView)
                    result.AddRange(PlayTargets.Scan(tree, game.Objects).Targets.Where(t => UpgradeScanKinds.Contains(t.Kind)));
                // The battle's Auto button, for the driver's battle wait (13 Dec 14:05, 165514614: a Tag Team battle left with Auto off by a restart
                // waited for a move that never came).
                if (name == PlayTargets.BattleHudView)
                    result.AddRange(PlayTargets.Scan(tree, game.Objects).Targets.Where(t => t.Kind == "battle-auto"));
            }
            catch (Exception e) when (e is UiReadException or RaidExtractor.ReadCheckException) { }
        }
        return result;
    }

    /// <summary>The popup covering the champion screen (it would take a click), or null.</summary>
    public static string? Covering(UiState s) => s.ChampionScreenOpen && s.Top?.Name != UiState.ChampionScreenView ? s.Top?.Name : null;

    /// <summary>A capture with <paramref name="r"/> marked and a caption; saved as &lt;folder&gt;/&lt;file&gt;. Null when no capture.</summary>
    /// <summary>A capture with <paramref name="r"/> marked and a caption; saved as &lt;folder&gt;/&lt;file&gt;. Null when no capture.</summary>
    /// <param name="deferred">Bot round 21: only the capture is made now (it must show the screen at the click); the marks and the PNG file are made on another thread (the file shows a moment later).</param>
    public static string? Overlay(string folder, string file, string caption, ClientRect r, Func<GameWindowInfo, string?> sizeCheck, bool deferred = false)
    {
        var (w, _) = GameWindow.Find();
        if (w is null || sizeCheck(w) is not null) return null;
        var (cap, _) = WindowCapture.Take(w);
        if (cap is null) return null;
        if (!deferred) return Draw(cap, folder, file, caption, r);
        _ = Task.Run(() => { try { Draw(cap, folder, file, caption, r); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or OpenCVException) { } });
        return Path.Combine(folder, file);
    }

    private static string Draw(Capture cap, string folder, string file, string caption, ClientRect r)
    {
        using (cap)
        {
            var img = cap.Image;
            var box = new Rect((int)Math.Round(r.X), (int)Math.Round(r.Y), (int)Math.Round(r.Width), (int)Math.Round(r.Height));
            img.Rectangle(new Rect(box.X - 3, box.Y - 3, box.Width + 6, box.Height + 6), Scalar.Yellow, 4);
            var (cx, cy) = r.Center;
            img.DrawMarker(new Point((int)cx, (int)cy), Scalar.Red, MarkerTypes.Cross, 24, 3);
            img.Rectangle(new Rect(0, 0, img.Width, 34), Scalar.Black, -1);
            img.PutText(caption, new Point(8, 24), HersheyFonts.HersheySimplex, 0.7, Scalar.Yellow, 2);
            Directory.CreateDirectory(folder);
            var png = Path.Combine(folder, file);
            img.SaveImage(png);
            return png;
        }
    }
}

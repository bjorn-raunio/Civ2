using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Civ2.Core;

namespace Civ2.App;

/// <summary>Developer tool: plays a game with the AI in the human seat and renders every screen to PNG files.</summary>
static class Screenshots
{
    public static void Run(string dir)
    {
        Directory.CreateDirectory(dir);
        var w = new MainWindow { WindowState = WindowState.Normal, Width = 1600, Height = 950, ShowInTaskbar = false, ShowActivated = false, Left = -5000, Top = -5000, WindowStartupLocation = WindowStartupLocation.Manual };
        w.Show();
        void Shot(string name, FrameworkElement? what = null)
        {
            w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var root = what ?? (FrameworkElement)w.Content;
            var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            if (what == null) bmp.Render(root);
            else
            {
                // A brush is independent of how far the element is scrolled.
                var v = new DrawingVisual(); var all = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
                using (var dc = v.RenderOpen()) { dc.DrawRectangle(Ui.Br("#1B1510"), null, all); dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all }, null, all); }
                bmp.Render(v);
            }
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(Path.Combine(dir, name + ".png"));
            png.Save(f);
        }
        Shot("00-start");
        var g = Game.New(new GameSettings { Seed = 5, MapType = "Pangaea" });
        w.StartGame(g);
        Shot("01-first-turn");
        void Play(int turns) { for (int i = 0; i < turns; i++) { new AiPlayer(g, g.Human).TakeTurn(); g.S.Offers.Clear(); g.EndTurn(); } }
        // The first turns are played through the real key and button handlers.
        void Press(Key k)
        {
            w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException("UI check failed: " + what); }
        Press(Key.B);
        Expect(g.CitiesOf(g.Human).Count() == 1, "B founds a settlement");
        Shot("01b-new-camp");
        Expect(w.ClickButton("Gatherers' Hut"), "the city screen offers the hut");
        var camp = g.Capital(g.Human)!;
        Expect(camp.Queue is ["b:gatherers_hut"], "clicking queues it");
        Press(Key.Escape); Press(Key.F1); Press(Key.Escape);
        g.SetResearch(g.Human, "persistence_hunting");
        for (int i = 0; i < 200 && g.S.Turn < 8; i++)
        {
            if (w.ScreenOpen) { Press(Key.Escape); if (camp.Queue.Count == 0) g.Enqueue(camp, "u:clubman"); if (g.Human.Researching == null) g.SetResearch(g.Human, "cooking"); }
            else if (g.IdleUnits(g.Human).Any()) { var u = g.IdleUnits(g.Human).First(); Press(g.D(u).Can(Ability.Work) ? Key.A : g.D(u).Can(Ability.Explore) ? Key.E : Key.F); }
            else Press(Key.Enter);
        }
        Expect(g.S.Turn == 8, "Enter advances the turns");
        Expect(camp.Buildings.Contains("gatherers_hut"), "the hut gets built");
        Press(Key.F9);
        Expect(File.Exists(Path.Combine(dir, "saves", "quicksave.json")), "F9 saves");
        Press(Key.F10); g = w.CurrentGame!;
        Expect(g.S.Turn == 8, "F10 loads");
        w.StartGame(g); Shot("01c-turn-8");
        Play(45); w.StartGame(g); Shot("02-prehistoric");
        w.DevShow("tech"); Shot("03-techs"); Shot("03-techs-whole", w.TechCanvas); w.DevShow("city"); Shot("04-camp");
        Play(125); w.StartGame(g); Shot("05-ancient");
        foreach (var s in new[] { "tech", "city", "civics", "diplomacy", "resources", "empire", "pedia", "menu" }) { w.DevShow(s); Shot("10-" + s); }
        w.DevShow("world"); Shot("20-world");
        w.Close();
    }
}

public partial class MainWindow
{
    internal bool ScreenOpen => _overlay.Visibility == Visibility.Visible;
    internal Game? CurrentGame => _g;
    internal FrameworkElement? TechCanvas => _techCanvas;

    /// <summary>Presses the first enabled button that shows the given text.</summary>
    internal bool ClickButton(string text)
    {
        static bool Shows(DependencyObject o, string s) => o is TextBlock t && t.Text == s || Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(o)).Any(i => Shows(VisualTreeHelper.GetChild(o, i), s));
        static Button? Find(DependencyObject o, string s)
        {
            if (o is Button b) return b.IsEnabled && Shows(b, s) ? b : null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) if (Find(VisualTreeHelper.GetChild(o, i), s) is { } hit) return hit;
            return null;
        }
        UpdateLayout();
        if (Find(_overlay, text) is not { } button) return false;
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        return true;
    }

    internal void DevShow(string screen)
    {
        CloseScreen();
        switch (screen)
        {
            case "tech": ShowTechs(); break;
            case "city": ShowCity(G.Capital(Me)!); break;
            case "civics": ShowCivics(); break;
            case "diplomacy": ShowDiplomacy(); break;
            case "resources": ShowResources(); break;
            case "empire": ShowEmpire(); break;
            case "pedia": ShowPedia(); break;
            case "menu": ShowMenu(); break;
            case "world": _map.RevealAll = true; for (int i = 0; i < 6; i++) _map.ZoomBy(1 / 1.15); _map.CenterOn(G.Map.Width / 2.0, G.Map.Height / 2.0); break;
        }
    }
}

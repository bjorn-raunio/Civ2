using System.IO;
using System.Windows;

namespace Civ2.App;

public partial class App : Application
{
    public static string DataDir { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DawnOfAges");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) =>
        {
            try { Directory.CreateDirectory(DataDir); File.AppendAllText(Path.Combine(DataDir, "crash.log"), $"{DateTime.Now}\n{x.Exception}\n\n"); } catch (IOException) { }
            MessageBox.Show(x.Exception.Message + "\n\nDetails were written to crash.log in " + DataDir, "Something went wrong");
            x.Handled = true;
        };
        // Developer tool: "Civ2.App --shots <folder>" renders every screen to PNG files and exits.
        if (e.Args is ["--shots", var dir, ..]) { DataDir = dir; Screenshots.Run(dir); Shutdown(); return; }
        MainWindow = new MainWindow();
        MainWindow.Show();
    }
}

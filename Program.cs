using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("FL Image Scanner")]
[assembly: AssemblyDescription("Local Harmor and BeepMap image scanner for FL Studio projects")]
[assembly: AssemblyProduct("FL Image Scanner")]
[assembly: AssemblyVersion("1.4.0.0")]

namespace FLImageScanner
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var iconData = typeof(Program).Assembly.GetManifestResourceStream("FLImageScanner.AppIcon.ico"))
            using (var icon = iconData == null ? null : new Icon(iconData))
            using (var window = new MainWindow(args))
            {
                if (icon != null) window.Icon = icon;
                Application.Run(window);
            }
        }
    }
}

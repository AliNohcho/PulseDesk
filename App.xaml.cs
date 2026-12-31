using System;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace PulseDesk
{
    public partial class App : Application
    {
        private Mutex _instanceMutex;
        private MainWindow _mainWindow;

        static App()
        {
            // SoftwareOnly keeps full DirectWrite typography while avoiding ~150+ MB AMD/D3D9 GPU driver heap
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            bool createdNew;
            _instanceMutex = new Mutex(true, @"Local\PulseDesk_Widget_SingleInstance", out createdNew);
            if (!createdNew)
            {
                Shutdown();
                return;
            }

            DispatcherUnhandledException += delegate (object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs args)
            {
                try
                {
                    string dir = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "PulseDesk");
                    System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.AppendAllText(
                        System.IO.Path.Combine(dir, "error.log"),
                        DateTime.Now.ToString("s") + " " + args.Exception.ToString() + Environment.NewLine);
                }
                catch { }
                args.Handled = true;
            };

            _mainWindow = new MainWindow();
            MainWindow = _mainWindow;
            _mainWindow.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_instanceMutex != null)
            {
                try { _instanceMutex.ReleaseMutex(); } catch { }
                _instanceMutex.Dispose();
                _instanceMutex = null;
            }
            base.OnExit(e);
        }
    }
}

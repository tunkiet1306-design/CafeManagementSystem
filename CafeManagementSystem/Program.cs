using CafeManagementSystem.Forms.Auth;
using System.Diagnostics;

namespace CafeManagementSystem
{
    internal static class Program
    {
        private static string LogFilePath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TheUitCoffee");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "crash.log");
            }
        }

        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, args) => HandleFatalOrUiException("UI Thread", args.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                if (args.ExceptionObject is Exception ex)
                    HandleFatalOrUiException("AppDomain", ex);
            };
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                WriteCrashLog("UnobservedTask", args.Exception);
                args.SetObserved();
            };

            Application.Run(new FrmLogin());
        }

        private static void HandleFatalOrUiException(string source, Exception ex)
        {
            WriteCrashLog(source, ex);
            try
            {
                Form? owner = Form.ActiveForm;
                string msg = $"Đã xảy ra lỗi không mong muốn ({source}):\n{ex.Message}\n\nChi tiết đã được ghi vào:\n{LogFilePath}";
                if (owner != null && !owner.IsDisposed && owner.Visible)
                    MessageBox.Show(owner, msg, "Lỗi ứng dụng", MessageBoxButtons.OK, MessageBoxIcon.Error);
                else
                    MessageBox.Show(msg, "Lỗi ứng dụng", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch
            {
                Debug.WriteLine(ex);
            }
        }

        public static void WriteCrashLog(string source, Exception ex)
        {
            try
            {
                string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex}\r\n----------------------------------------\r\n";
                File.AppendAllText(LogFilePath, entry);
            }
            catch { }
        }
    }
}
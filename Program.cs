using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Delos
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 1 && args[0] == "--selftest")
            {
                string outFile = args.Length >= 2 ? args[1] : Path.Combine(Path.GetTempPath(), "delos-selftest.txt");
                return SelfTest(outFile);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => LogCrash(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogCrash(e.ExceptionObject as Exception);

            try
            {
                SettingsConfig settings = SettingsStore.Load();
                Application.Run(new MainForm(settings));
                return 0;
            }
            catch (Exception ex)
            {
                LogCrash(ex);
                try
                {
                    MessageBox.Show("DELOS could not start:\r\n\r\n" + ex.Message, "DELOS",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
                return 1;
            }
        }

        static void LogCrash(Exception ex)
        {
            try
            {
                if (!Directory.Exists(SettingsStore.Dir)) Directory.CreateDirectory(SettingsStore.Dir);
                File.AppendAllText(Path.Combine(SettingsStore.Dir, "crash.log"),
                    DateTime.Now.ToString("s") + "  " + (ex == null ? "unknown" : ex.ToString()) + Environment.NewLine);
            }
            catch { }
        }

        static int SelfTest(string outFile)
        {
            StringBuilder collected = new StringBuilder();
            int code = 1;
            try
            {
                string cmd = Environment.ExpandEnvironmentVariables("%SystemRoot%\\System32\\cmd.exe");
                using (ConPtySession s = ConPtySession.Start(cmd,
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), 80, 24,
                    Guid.NewGuid().ToString(), "{SELFTEST}"))
                {
                    s.DataReceived += bytes =>
                    {
                        lock (collected) collected.Append(Encoding.UTF8.GetString(bytes));
                    };
                    Thread.Sleep(400);
                    s.Write("echo DELOS_SELFTEST_OK\r\n");
                    Stopwatch sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 8000)
                    {
                        lock (collected)
                        {
                            if (collected.ToString().IndexOf("DELOS_SELFTEST_OK", StringComparison.Ordinal) > 0) break;
                        }
                        Thread.Sleep(80);
                    }
                    lock (collected)
                        code = collected.ToString().IndexOf("DELOS_SELFTEST_OK", StringComparison.Ordinal) > 0 ? 0 : 1;
                }
            }
            catch (Exception ex)
            {
                lock (collected) collected.Append("\r\nSELFTEST EXCEPTION: " + ex);
                code = 1;
            }
            try { File.WriteAllText(outFile, collected.ToString(), Encoding.UTF8); } catch { }
            return code;
        }
    }
}

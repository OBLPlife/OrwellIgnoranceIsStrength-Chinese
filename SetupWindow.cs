using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.6.2")]
[assembly: AssemblyTitle(Installer.Title)]
[assembly: AssemblyDescription("安装和还原《奥威尔：无知即力量》简体中文补丁")]
[assembly: AssemblyVersion(Installer.Version + ".0")]
[assembly: AssemblyFileVersion(Installer.Version + ".0")]
[assembly: AssemblyInformationalVersion(Installer.Version)]

internal sealed class Result
{
    internal readonly int Code;
    internal readonly string Message;
    internal readonly bool Changed;
    internal Result(int code, string message, bool changed = false)
    {
        Code = code; Message = message; Changed = changed;
    }
}

internal static class Installer
{
    internal const string Version = "0.1.1";
    internal const string Title = "奥威尔：无知即力量 汉化补丁 v" + Version;
    static readonly string Exe = Assembly.GetExecutingAssembly().Location;
    static readonly string Game = Path.GetDirectoryName(Exe);

    static bool GameRunning()
    {
        foreach (Process process in Process.GetProcessesByName("Ignorance"))
        {
            using (process)
            {
                try
                {
                    if (String.Equals(Path.GetDirectoryName(process.MainModule.FileName), Game,
                                      StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        return false;
    }

    static Result Execute(bool restore, Func<string,bool,bool> confirm, Action<int, string> status)
    {
        status(0, "检查游戏目录");
        if (!File.Exists(Path.Combine(Game, "Ignorance.exe")) ||
            !Directory.Exists(Path.Combine(Game, "Ignorance_Data")) || !OrwellZh.GameFolder(Game))
            return new Result(1, "请把安装器放进《奥威尔：无知即力量》的游戏根目录，与 Ignorance.exe 放在一起。");
        if (GameRunning()) return new Result(1, "请先退出正在运行的《奥威尔：无知即力量》。");
        try
        {
            bool changed, partial;
            string message = OrwellZh.Execute(Game, restore ? "restore" : "install", status, confirm, out changed, out partial);
            return new Result(partial ? 3 : 0, message, changed);
        }
        catch (OperationCanceledException) { return new Result(2, restore ? "已取消还原。" : "已取消安装。"); }
    }

    internal static Result Run(bool restore, Func<bool> confirm, Action<int, string> status)
    {
        return RunWithPrompt(restore, delegate(string question, bool partial) { return confirm(); }, status, true);
    }

    internal static Result RunWithPrompt(bool restore, Func<string,bool,bool> confirm, Action<int, string> status, bool logCancellation = false)
    {
        Result result;
        string warning = null;
        try
        {
            string lockName;
            using (var sha = SHA256.Create())
                lockName = @"Local\OrwellZhSetup-" +
                    BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Game.ToUpperInvariant()))).Replace("-", "");
            using (var mutex = new Mutex(false, lockName))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) return new Result(1, "此目录中已有一个汉化安装操作正在进行。");
                try
                {
                    result = Execute(restore, delegate(string text, bool partial) { warning = text; return confirm(text, partial); }, status);
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
        catch (Exception ex) { result = new Result(1, ex.Message); }
        // Declining the interactive prompt leaves the directory untouched.
        if (result.Code == 2 && !logCancellation) return result;
        // A misplaced copy must not leave even a log in an unrelated folder.
        if (result.Code != 0 && !OrwellZh.GameFolder(Game)) return result;
        try
        {
            string log = (warning == null ? "" : warning + Environment.NewLine) + result.Message;
            if (OrwellZh.Plain(Game, Path.ChangeExtension(Path.GetFileName(Exe), ".log")))
                File.WriteAllText(Path.ChangeExtension(Exe, ".log"), log + Environment.NewLine, new UTF8Encoding(false));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (result.Code == 0 && result.Changed) status(100, result.Message);
        return result;
    }

    [STAThread]
    static int Main(string[] args)
    {
        bool quiet = false, restore = false, accept = false;
        foreach (string arg in args)
        {
            switch (arg.ToLowerInvariant())
            {
                case "/quiet": quiet = true; break;
                case "/restore": restore = true; break;
                case "/accept-risk": accept = true; break;
                default: return 1;
            }
        }
        // The explicit switch covers verified, fully compatible variations only.
        // Never treat a silent command as consent to omissions or conflicts.
        if (quiet) return RunWithPrompt(restore, delegate(string text, bool partial) {
            return accept && !partial;
        }, delegate { }, true).Code;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var form = new PatchWindow())
        {
            Application.Run(form);
            return form.ExitCode;
        }
    }
}

internal sealed class PatchWindow : Form
{
    readonly Button install = new Button(), restore = new Button();
    internal int ExitCode { get; private set; }
    bool? failedRestore;

    internal PatchWindow()
    {
        Text = Installer.Title;
        Font = new Font("Microsoft YaHei UI", 10F);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(380, 84);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        install.Text = "安装"; install.Name = "InstallButton"; install.SetBounds(60, 22, 120, 40);
        restore.Text = "还原"; restore.Name = "RestoreButton"; restore.SetBounds(200, 22, 120, 40);
        Controls.AddRange(new Control[] { install, restore });
        install.Click += delegate { Start(false); };
        restore.Click += delegate { Start(true); };
    }

    void Start(bool restoring)
    {
        Result result;
        install.Enabled = restore.Enabled = false;
        UseWaitCursor = true;
        try
        {
            using (var dialog = new ProgressWindow(restoring))
            {
                dialog.ShowDialog(this);
                result = dialog.Outcome;
            }
        }
        finally
        {
            UseWaitCursor = false;
            install.Enabled = restore.Enabled = true;
        }
        if (result == null || result.Code != 0)
        {
            ExitCode = result == null ? 1 : result.Code;
            failedRestore = restoring;
        }
        else if (result.Changed || failedRestore == restoring)
        {
            ExitCode = 0;
            failedRestore = null;
        }
        if (result != null && result.Code == 3)
            CompatibilityDialog.ShowDetails(this, result.Message, restoring, false);
        else if (result != null)
            MessageBox.Show(this, result.Message, Text, MessageBoxButtons.OK,
                            result.Code == 0 || result.Code == 2 ? MessageBoxIcon.Information : MessageBoxIcon.Error);
    }
}

internal static class CompatibilityDialog
{
    internal static bool ShowDetails(Form owner, string message, bool restoring, bool ask)
    {
        string verb = restoring ? "还原" : "安装";
        using (var form = new Form())
        {
            form.Text = Installer.Title + " · " + (ask ? "确认" + verb : verb + "结果");
            form.Font = SystemFonts.MessageBoxFont;
            form.AutoScaleMode = AutoScaleMode.Dpi;
            form.AutoScaleDimensions = new SizeF(96, 96);
            form.StartPosition = FormStartPosition.CenterParent;
            form.MinimizeBox = false;
            form.ShowInTaskbar = false;
            form.ClientSize = new Size(610, 386);
            form.MinimumSize = new Size(440, 265);
            var detail = new TextBox { Multiline = true, ReadOnly = true, BackColor = SystemColors.Window,
                ScrollBars = ScrollBars.Vertical, WordWrap = true, Text = message, TabIndex = 2,
                AccessibleName = verb + "详情", Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom | AnchorStyles.Right };
            detail.SetBounds(12, 12, 586, 318);
            form.Controls.Add(detail);
            var cancel = new Button { Text = ask ? "取消" + verb : "确定", TabIndex = 0,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right, DialogResult = DialogResult.Cancel };
            cancel.SetBounds(492, 341, 106, 34);
            form.Controls.Add(cancel);
            form.AcceptButton = form.CancelButton = cancel;
            if (ask)
            {
                var proceed = new Button { Text = restoring ? "继续还原安全项" : "继续安装兼容项",
                    TabIndex = 1, Anchor = AnchorStyles.Bottom | AnchorStyles.Right, DialogResult = DialogResult.Yes };
                proceed.SetBounds(322, 341, 160, 34);
                form.Controls.Add(proceed);
            }
            form.ActiveControl = cancel;
            return form.ShowDialog(owner) == DialogResult.Yes;
        }
    }
}

internal sealed class ProgressWindow : Form
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int SetWindowTheme(IntPtr window, string app, string classes);

    readonly ProgressBar progress = new ProgressBar();
    readonly Label stage = new Label();
    readonly Label percentage = new Label();
    readonly BackgroundWorker worker = new BackgroundWorker();
    internal Result Outcome { get; private set; }

    internal ProgressWindow(bool restoring)
    {
        Text = Installer.Title;
        Font = SystemFonts.MessageBoxFont;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(380, 84);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ControlBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        stage.Name = "OperationStage";
        stage.SetBounds(14, 7, 352, 22);
        stage.TextAlign = ContentAlignment.MiddleLeft;
        stage.UseMnemonic = false;
        stage.AutoEllipsis = true;
        progress.Name = "OperationProgress"; progress.AccessibleName = "操作进度";
        progress.SetBounds(14, 35, 290, 26);
        progress.Style = ProgressBarStyle.Continuous;
        progress.TabStop = false;
        // Keep the native progress control. Disable the theme on this control
        // alone so it paints the specified green immediately, without a tween.
        progress.HandleCreated += delegate {
            if (!SystemInformation.HighContrast) {
                SetWindowTheme(progress.Handle, "", "");
                progress.ForeColor = Color.FromArgb(6, 176, 37);
            }
        };
        percentage.Name = "ProgressPercent"; percentage.SetBounds(312, 35, 54, 26);
        percentage.TextAlign = ContentAlignment.MiddleRight;
        percentage.UseMnemonic = false;
        Controls.AddRange(new Control[] { stage, progress, percentage });
        string operation = restoring ? "还原" : "安装";
        SetProgress(0, "准备" + operation);

        worker.WorkerReportsProgress = true;
        worker.DoWork += delegate(object sender, DoWorkEventArgs e)
        {
            e.Result = Installer.RunWithPrompt(restoring,
                delegate(string question, bool partial) {
                    return (bool)Invoke(new Func<string,bool>(delegate(string text) {
                        if (partial || text.Length > 650)
                            return CompatibilityDialog.ShowDetails(this, text, restoring, true);
                        return Ask(text);
                    }), question);
                },
                delegate(int value, string message) {
                    if (value < 100) worker.ReportProgress(value, operation + " · " + message);
                });
        };
        worker.ProgressChanged += delegate(object sender, ProgressChangedEventArgs e)
        {
            SetProgress(e.ProgressPercentage, (string)e.UserState);
        };
        worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
        {
            Outcome = e.Error == null ? (Result)e.Result : new Result(1, e.Error.Message);
            if (Outcome.Code == 0 && Outcome.Changed)
            {
                SetProgress(100, Outcome.Message);
                Refresh();
            }
            Close();
        };
        Shown += delegate { worker.RunWorkerAsync(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (Outcome == null && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        };
        Disposed += delegate { worker.Dispose(); };
    }

    bool Ask(string question)
    {
        return MessageBox.Show(this, question, Installer.Title, MessageBoxButtons.YesNo,
                               MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    void SetProgress(int percent, string message)
    {
        stage.Text = message;
        progress.Value = percent;
        percentage.Text = percent.ToString(CultureInfo.CurrentCulture) + "%";
    }
}

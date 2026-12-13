// DeskHub_Setup_v2.8.0.exe — Instalador & Desinstalador Nativo Windows (Single-File Commercial Wizard)
// Compilado em C# 5 (.NET Framework 4.x nativo do Windows) com DeskHub.exe, deskhub.ico e read_toasts.py embutidos!
// Flags suportadas:
//   (sem argumentos) -> Wizard Dark-Mode interativo (3 etapas)
//   /silent          -> Instala silenciosamente em %LOCALAPPDATA%\Programs\DeskHub e registra no Windows
//   /uninstall       -> Desinstalador oficial (chamado por Configuracoes do Windows -> Aplicativos ou Uninstall.exe)

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("DeskHub Studio Setup")]
[assembly: AssemblyProduct("DeskHub Studio")]
[assembly: AssemblyCompany("DeskHub Studio")]
[assembly: AssemblyVersion("2.8.1.0")]
[assembly: AssemblyFileVersion("2.8.1.0")]

namespace DeskHubSetup
{
    internal static class InstallerCore
    {
        public const string APP_NAME = "DeskHub Studio";
        public const string APP_VERSION = "2.8.1";
        public const string PUBLISHER = "DeskHub Studio";
        public const string UNINST_REG = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DeskHub";
        public const string RUN_REG = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string DefaultInstallDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\DeskHub");
        }

        public static void StopRunningDeskHub()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("DeskHub"))
                {
                    try { p.Kill(); p.WaitForExit(1500); } catch { }
                }
                Thread.Sleep(350);
            }
            catch { }
        }

        public static void ExtractResource(string resName, string destPath)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resName))
            {
                if (s == null) throw new Exception("Recurso interno nao encontrado: " + resName);
                using (FileStream fs = new FileStream(destPath, FileMode.Create, FileAccess.Write))
                {
                    s.CopyTo(fs);
                }
            }
        }

        public static void CreateShortcut(string lnkPath, string targetPath, string args, string workDir, string iconPath, string description)
        {
            string dir = Path.GetDirectoryName(lnkPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type scType = sc.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetPath });
            scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { args ?? "" });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
            if (!string.IsNullOrEmpty(iconPath)) scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { iconPath + ",0" });
            if (!string.IsNullOrEmpty(description)) scType.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description });
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }

        public static void Install(string installDir, bool desktopShortcut, bool startMenuShortcut, bool autoStart, Action<int, string> onProgress)
        {
            if (onProgress != null) onProgress(10, "Encerrando versoes anteriores do DeskHub...");
            StopRunningDeskHub();

            if (onProgress != null) onProgress(25, "Criando diretorio de instalacao...");
            Directory.CreateDirectory(installDir);

            string exeDest = Path.Combine(installDir, "DeskHub.exe");
            string icoDest = Path.Combine(installDir, "deskhub.ico");
            string pyDest  = Path.Combine(installDir, "read_toasts.py");
            string uninstDest = Path.Combine(installDir, "Uninstall.exe");

            if (onProgress != null) onProgress(45, "Extraindo DeskHub Studio v" + APP_VERSION + "...");
            ExtractResource("DeskHub.exe", exeDest);
            ExtractResource("deskhub.ico", icoDest);
            try { ExtractResource("read_toasts.py", pyDest); } catch { }

            if (onProgress != null) onProgress(65, "Instalando desinstalador oficial...");
            string selfExe = Assembly.GetExecutingAssembly().Location;
            if (!string.Equals(Path.GetFullPath(selfExe), Path.GetFullPath(uninstDest), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(selfExe, uninstDest, true);
            }

            if (onProgress != null) onProgress(80, "Criando atalhos do Windows...");
            if (startMenuShortcut)
            {
                string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "DeskHub Studio");
                CreateShortcut(Path.Combine(smDir, "DeskHub Studio.lnk"), exeDest, "", installDir, icoDest, "DeskHub Studio — Central de Controle Smart Display");
                CreateShortcut(Path.Combine(smDir, "Desinstalar DeskHub Studio.lnk"), uninstDest, "/uninstall", installDir, icoDest, "Remover DeskHub Studio");
            }
            if (desktopShortcut)
            {
                string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(Path.Combine(desk, "DeskHub Studio.lnk"), exeDest, "", installDir, icoDest, "DeskHub Studio — Central de Controle Smart Display");
            }

            if (onProgress != null) onProgress(92, "Registrando em Aplicativos do Windows...");
            using (var rk = Registry.CurrentUser.CreateSubKey(UNINST_REG))
            {
                if (rk != null)
                {
                    rk.SetValue("DisplayName", APP_NAME);
                    rk.SetValue("DisplayVersion", APP_VERSION);
                    rk.SetValue("Publisher", PUBLISHER);
                    rk.SetValue("InstallLocation", installDir);
                    rk.SetValue("DisplayIcon", icoDest);
                    rk.SetValue("UninstallString", "\"" + uninstDest + "\" /uninstall");
                    rk.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    rk.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    rk.SetValue("EstimatedSize", 256, RegistryValueKind.DWord);
                }
            }

            using (var rk = Registry.CurrentUser.OpenSubKey(RUN_REG, true))
            {
                if (rk != null)
                {
                    if (autoStart) rk.SetValue("DeskHub", "\"" + exeDest + "\" --minimized");
                    else rk.DeleteValue("DeskHub", false);
                }
            }

            // Limpa pasta legada do Menu Iniciar se existir
            try
            {
                string oldSm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "DeskHub");
                if (Directory.Exists(oldSm)) Directory.Delete(oldSm, true);
            }
            catch { }

            if (onProgress != null) onProgress(100, "Instalacao concluida com sucesso!");
        }

        public static void Uninstall(bool silent)
        {
            if (!silent)
            {
                if (MessageBox.Show("Deseja desinstalar o DeskHub Studio v" + APP_VERSION + " deste computador?\n\nSuas configuracoes de APIs em %APPDATA%\\DeskHub serao preservadas caso reinstale depois.",
                    "Desinstalar DeskHub Studio", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }

            StopRunningDeskHub();

            string installDir = DefaultInstallDir();
            try
            {
                using (var rk = Registry.CurrentUser.OpenSubKey(UNINST_REG, false))
                {
                    if (rk != null)
                    {
                        string loc = rk.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrEmpty(loc)) installDir = loc;
                    }
                }
            }
            catch { }

            try { using (var rk = Registry.CurrentUser.OpenSubKey(RUN_REG, true)) { if (rk != null) rk.DeleteValue("DeskHub", false); } } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UNINST_REG, false); } catch { }

            try
            {
                string deskLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "DeskHub Studio.lnk");
                if (File.Exists(deskLnk)) File.Delete(deskLnk);
            }
            catch { }

            try
            {
                string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "DeskHub Studio");
                if (Directory.Exists(smDir)) Directory.Delete(smDir, true);
            }
            catch { }

            // Remove arquivos (agenda remocao da pasta via cmd apos 1.5s para liberar Uninstall.exe)
            try
            {
                string exePath = Path.Combine(installDir, "DeskHub.exe");
                if (File.Exists(exePath)) File.Delete(exePath);
                string icoPath = Path.Combine(installDir, "deskhub.ico");
                if (File.Exists(icoPath)) File.Delete(icoPath);
                string pyPath = Path.Combine(installDir, "read_toasts.py");
                if (File.Exists(pyPath)) File.Delete(pyPath);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/C ping 127.0.0.1 -n 3 > nul & rd /s /q \"" + installDir + "\"",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true
                });
            }
            catch { }

            if (!silent)
                MessageBox.Show("DeskHub Studio foi removido com sucesso!", "Desinstalacao Concluida", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    public class SetupWizardForm : Form
    {
        private readonly Color BG     = Color.FromArgb(14, 17, 24);
        private readonly Color CARD   = Color.FromArgb(22, 26, 37);
        private readonly Color INPUT  = Color.FromArgb(13, 16, 23);
        private readonly Color BORDER = Color.FromArgb(42, 50, 70);
        private readonly Color CYAN   = Color.FromArgb(0, 200, 255);
        private readonly Color GREEN  = Color.FromArgb(30, 215, 96);
        private readonly Color MUTED  = Color.FromArgb(146, 158, 182);

        private Panel _pStep1, _pStep2, _pStep3;
        private TextBox _txtDir;
        private CheckBox _chkDesk, _chkStart, _chkAuto, _chkLaunch;
        private ProgressBar _prog;
        private Label _lblProg;
        private Button _btnAction, _btnCancel;
        private int _step = 1;

        public SetupWizardForm()
        {
            DoubleBuffered = true;
            Text = "Instalador — DeskHub Studio v" + InstallerCore.APP_VERSION;
            ClientSize = new Size(540, 410);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BG; ForeColor = Color.White;
            Font = new Font("Segoe UI", 9.5f);

            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("deskhub.ico"))
                    if (s != null) Icon = new Icon(s);
            }
            catch { }

            BuildHeader();
            BuildSteps();
            BuildFooter();
            ShowStep(1);
        }

        private void BuildHeader()
        {
            var hdr = new Panel { Left = 0, Top = 0, Width = 540, Height = 86, BackColor = Color.FromArgb(10, 13, 19) };
            hdr.Paint += delegate(object s, PaintEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, 540, 4), CYAN, Color.FromArgb(145, 90, 255), 0f))
                    g.FillRectangle(br, 0, 0, 540, 4);
                using (var penB = new Pen(Color.FromArgb(30, 36, 52), 1f)) g.DrawLine(penB, 0, 85, 540, 85);
            };
            var pic = new PictureBox { Left = 18, Top = 17, Width = 52, Height = 52, BackColor = Color.FromArgb(10, 13, 19), SizeMode = PictureBoxSizeMode.Zoom };
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon-128.png"))
                    if (s != null) pic.Image = Image.FromStream(s);
            }
            catch { }
            hdr.Controls.Add(pic);
            hdr.Controls.Add(new Label { Text = "DeskHub Studio  v" + InstallerCore.APP_VERSION, Left = 82, Top = 20, Width = 360, Height = 28, Font = new Font("Segoe UI", 15f, FontStyle.Bold), ForeColor = Color.White });
            hdr.Controls.Add(new Label { Text = "Central Oficial · Mini (1.8\") · Pro Touch (2.4\") · Circle (1.28\")", Left = 84, Top = 50, Width = 440, Height = 20, Font = new Font("Segoe UI", 8.8f), ForeColor = CYAN });
            Controls.Add(hdr);
        }

        private void BuildSteps()
        {
            // STEP 1: Opcoes
            _pStep1 = new Panel { Left = 0, Top = 86, Width = 540, Height = 266, BackColor = BG };
            _pStep1.Controls.Add(new Label { Text = "Bem-vindo ao assistente de instalacao do DeskHub Studio!", Left = 22, Top = 16, Width = 496, Height = 22, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), ForeColor = Color.White });
            _pStep1.Controls.Add(new Label { Text = "Instala o app nativo (Spotify API, Discord RPC, Steam API, Volume HUD, Monitor PC e Touch)\nsem precisar de permissoes de administrador e com registro oficial no Windows.", Left = 22, Top = 42, Width = 496, Height = 36, ForeColor = MUTED, Font = new Font("Segoe UI", 8.5f) });

            var cDir = new Panel { Left = 22, Top = 88, Width = 496, Height = 64, BackColor = CARD };
            cDir.Controls.Add(new Label { Text = "Pasta de instalacao:", Left = 12, Top = 8, Width = 200, ForeColor = CYAN, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) });
            _txtDir = new TextBox { Left = 12, Top = 30, Width = 382, BackColor = INPUT, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Text = InstallerCore.DefaultInstallDir() };
            cDir.Controls.Add(_txtDir);
            var btnBrowse = new Button { Text = "Alterar...", Left = 402, Top = 29, Width = 82, Height = 24, BackColor = INPUT, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnBrowse.FlatAppearance.BorderColor = BORDER;
            btnBrowse.Click += delegate
            {
                using (var dlg = new FolderBrowserDialog { SelectedPath = _txtDir.Text, Description = "Escolha onde instalar o DeskHub Studio" })
                    if (dlg.ShowDialog() == DialogResult.OK) _txtDir.Text = dlg.SelectedPath;
            };
            cDir.Controls.Add(btnBrowse);
            _pStep1.Controls.Add(cDir);

            var cOpt = new Panel { Left = 22, Top = 162, Width = 496, Height = 92, BackColor = CARD };
            _chkDesk  = new CheckBox { Text = "Criar atalho na Area de Trabalho", Left = 14, Top = 12, Width = 230, Checked = true, ForeColor = Color.White };
            _chkStart = new CheckBox { Text = "Criar atalho no Menu Iniciar", Left = 256, Top = 12, Width = 226, Checked = true, ForeColor = Color.White };
            _chkAuto  = new CheckBox { Text = "Iniciar automaticamente com o Windows (bandeja)", Left = 14, Top = 40, Width = 460, Checked = true, ForeColor = Color.White };
            _chkLaunch = new CheckBox { Text = "Abrir DeskHub Studio ao concluir a instalacao", Left = 14, Top = 64, Width = 460, Checked = true, ForeColor = GREEN };
            cOpt.Controls.AddRange(new Control[] { _chkDesk, _chkStart, _chkAuto, _chkLaunch });
            _pStep1.Controls.Add(cOpt);
            Controls.Add(_pStep1);

            // STEP 2: Progresso
            _pStep2 = new Panel { Left = 0, Top = 86, Width = 540, Height = 266, BackColor = BG, Visible = false };
            _pStep2.Controls.Add(new Label { Text = "Instalando DeskHub Studio...", Left = 24, Top = 60, Width = 490, Height = 28, Font = new Font("Segoe UI", 13f, FontStyle.Bold), ForeColor = Color.White });
            _lblProg = new Label { Text = "Preparando arquivos...", Left = 24, Top = 96, Width = 490, Height = 22, ForeColor = CYAN };
            _prog = new ProgressBar { Left = 24, Top = 128, Width = 490, Height = 24, Style = ProgressBarStyle.Continuous };
            _pStep2.Controls.AddRange(new Control[] { _lblProg, _prog });
            Controls.Add(_pStep2);

            // STEP 3: Concluido
            _pStep3 = new Panel { Left = 0, Top = 86, Width = 540, Height = 266, BackColor = BG, Visible = false };
            _pStep3.Controls.Add(new Label { Text = "Instalacao concluida com sucesso!", Left = 24, Top = 46, Width = 490, Height = 30, Font = new Font("Segoe UI", 14f, FontStyle.Bold), ForeColor = GREEN });
            _pStep3.Controls.Add(new Label {
                Text = "O DeskHub Studio v" + InstallerCore.APP_VERSION + " foi instalado e registrado em Aplicativos do Windows.\n\nProximos passos:\n  • Conecte seu ESP8266 e clique em 'Auto-Descobrir na Rede'\n  • Configure Spotify API, Discord RPC ou Steam API em 1 minuto\n  • Use Ctrl+Alt+T para trocar telas mesmo jogando!",
                Left = 24, Top = 88, Width = 490, Height = 126, ForeColor = Color.LightGray, Font = new Font("Segoe UI", 9.2f)
            });
            Controls.Add(_pStep3);
        }

        private void BuildFooter()
        {
            var ft = new Panel { Left = 0, Top = 352, Width = 540, Height = 58, BackColor = Color.FromArgb(10, 13, 19) };
            ft.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Color.FromArgb(30, 36, 52), 1f)) e.Graphics.DrawLine(p, 0, 0, 540, 0); };
            ft.Controls.Add(new Label { Text = "DeskHub Studio · Zero dependencias · Desinstalavel no Windows", Left = 20, Top = 21, Width = 310, ForeColor = MUTED, Font = new Font("Segoe UI", 8f) });

            _btnCancel = new Button { Text = "Cancelar", Left = 336, Top = 13, Width = 86, Height = 32, BackColor = CARD, ForeColor = MUTED, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            _btnCancel.FlatAppearance.BorderColor = BORDER;
            _btnCancel.Click += delegate { Close(); };

            _btnAction = new Button { Text = "Instalar", Left = 428, Top = 13, Width = 92, Height = 32, BackColor = GREEN, ForeColor = Color.Black, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 9.2f, FontStyle.Bold) };
            _btnAction.FlatAppearance.BorderSize = 0;
            _btnAction.Click += OnActionClick;

            ft.Controls.AddRange(new Control[] { _btnCancel, _btnAction });
            Controls.Add(ft);
        }

        private void ShowStep(int s)
        {
            _step = s;
            _pStep1.Visible = (s == 1);
            _pStep2.Visible = (s == 2);
            _pStep3.Visible = (s == 3);
            if (s == 1) { _btnAction.Text = "Instalar"; _btnAction.Enabled = true; _btnCancel.Visible = true; }
            else if (s == 2) { _btnAction.Text = "Aguarde..."; _btnAction.Enabled = false; _btnCancel.Visible = false; }
            else { _btnAction.Text = "Concluir"; _btnAction.Enabled = true; _btnCancel.Visible = false; }
        }

        private void OnActionClick(object sender, EventArgs e)
        {
            if (_step == 1)
            {
                string dir = _txtDir.Text.Trim();
                if (string.IsNullOrEmpty(dir)) dir = InstallerCore.DefaultInstallDir();
                bool desk = _chkDesk.Checked, start = _chkStart.Checked, auto = _chkAuto.Checked;
                ShowStep(2);

                Task.Run(delegate
                {
                    try
                    {
                        InstallerCore.Install(dir, desk, start, auto, delegate(int pct, string msg)
                        {
                            BeginInvoke(new Action(delegate { _prog.Value = Math.Max(0, Math.Min(100, pct)); _lblProg.Text = msg; }));
                            Thread.Sleep(140);
                        });
                        BeginInvoke(new Action(delegate { ShowStep(3); }));
                    }
                    catch (Exception ex)
                    {
                        BeginInvoke(new Action(delegate
                        {
                            MessageBox.Show("Erro durante a instalacao:\n" + ex.Message, "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            ShowStep(1);
                        }));
                    }
                });
            }
            else if (_step == 3)
            {
                if (_chkLaunch.Checked)
                {
                    try
                    {
                        string exe = Path.Combine(_txtDir.Text.Trim(), "DeskHub.exe");
                        if (File.Exists(exe)) Process.Start(new ProcessStartInfo { FileName = exe, WorkingDirectory = Path.GetDirectoryName(exe) });
                    }
                    catch { }
                }
                Close();
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool silent = false, uninstall = false;
            if (args != null)
            {
                foreach (var a in args)
                {
                    string low = (a ?? "").ToLowerInvariant();
                    if (low == "/silent" || low == "-silent" || low == "/s") silent = true;
                    if (low == "/uninstall" || low == "-uninstall" || low == "/u") uninstall = true;
                }
            }

            if (uninstall)
            {
                InstallerCore.Uninstall(silent);
                return;
            }

            if (silent)
            {
                InstallerCore.Install(InstallerCore.DefaultInstallDir(), true, true, true, null);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupWizardForm());
        }
    }
}

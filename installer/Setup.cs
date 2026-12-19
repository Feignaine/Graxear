// Graxify Setup: a small per-user installer (no administrator rights needed).
//
//   Graxify-Setup.exe                      installer window
//   Graxify-Setup.exe /S [/DIR=path] [/NODESKTOP]
//                                          silent install
//   Uninstall.exe /uninstall [/S] [/PURGE] uninstall (/PURGE also deletes settings and playlists)
//   /TESTROOT=path                         puts every file, shortcut and registry entry somewhere harmless
//                                          (used by the automated tests)
//
// Built by package.ps1, which embeds Graxify.exe, the icon and the license files as resources.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

internal static class Setup
{
    public const string AppName = "Graxify";
    public const string Publisher = "Graxify contributors";
    // Files this installer owns inside the install folder. Anything else there is left alone.
    public static readonly string[] InstalledFiles = { "Graxify.exe", "LICENSE.txt", "THIRD-PARTY-NOTICES.txt", "Uninstall.exe" };

    public static bool Silent;
    public static bool UninstallMode;
    public static bool Purge;
    public static bool Desktop = true;
    public static string Directory;
    public static string TestRoot;

    [STAThread]
    private static int Main(string[] args)
    {
        foreach (string arg in args)
        {
            string upper = arg.ToUpperInvariant();
            if (upper == "/S" || upper == "/SILENT") Silent = true;
            else if (upper == "/UNINSTALL") UninstallMode = true;
            else if (upper == "/PURGE") Purge = true;
            else if (upper == "/NODESKTOP") Desktop = false;
            else if (upper.StartsWith("/DIR=")) Directory = arg.Substring(5).Trim('"');
            else if (upper.StartsWith("/TESTROOT=")) TestRoot = arg.Substring(10).Trim('"');
        }
        // An Uninstall.exe started from Windows Settings without arguments still uninstalls.
        if (String.Equals(System.IO.Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location), "Uninstall", StringComparison.OrdinalIgnoreCase))
            UninstallMode = true;

        if (Silent)
        {
            try
            {
                if (UninstallMode) Installer.Uninstall(Installer.CurrentInstallDirectory(), Purge, null);
                else Installer.Install(Directory ?? Installer.DefaultDirectory(), Desktop, null);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        Application app = new Application();
        app.ShutdownMode = ShutdownMode.OnMainWindowClose;
        return app.Run(new SetupWindow(UninstallMode));
    }

    public static Stream Resource(string name)
    {
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
    }
}

// ───────────────────────────── The work ─────────────────────────────

internal static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Graxify";
    private const string TestUninstallKey = @"Software\GraxifySetupTest\Uninstall\Graxify";

    private static string LocalAppData
    {
        get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); }
    }

    private static string RegistryPath
    {
        get { return Setup.TestRoot != null ? TestUninstallKey : UninstallKey; }
    }

    public static string StartMenuFolder
    {
        get
        {
            return Setup.TestRoot != null ? System.IO.Path.Combine(Setup.TestRoot, "StartMenu")
                : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        }
    }

    public static string DesktopFolder
    {
        get
        {
            return Setup.TestRoot != null ? System.IO.Path.Combine(Setup.TestRoot, "Desktop")
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
    }

    // Where Graxify keeps settings, playlists and the list of music folders.
    public static string UserDataFolder
    {
        get
        {
            return Setup.TestRoot != null ? System.IO.Path.Combine(Setup.TestRoot, "UserData")
                : System.IO.Path.Combine(LocalAppData, "Graxify");
        }
    }

    public static string DefaultDirectory()
    {
        string existing = InstalledDirectory();
        if (existing != null) return existing;
        return Setup.TestRoot != null ? System.IO.Path.Combine(Setup.TestRoot, "Programs", "Graxify")
            : System.IO.Path.Combine(LocalAppData, "Programs", "Graxify");
    }

    // The folder of an earlier install, from its Windows "Installed apps" entry.
    public static string InstalledDirectory()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                string location = key == null ? null : key.GetValue("InstallLocation") as string;
                return !String.IsNullOrEmpty(location) && File.Exists(System.IO.Path.Combine(location, "Graxify.exe")) ? location : null;
            }
        }
        catch
        {
            return null;
        }
    }

    public static string InstalledVersion()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath))
                return key == null ? null : key.GetValue("DisplayVersion") as string;
        }
        catch
        {
            return null;
        }
    }

    // The uninstaller removes the copy it was started from; otherwise the registered one.
    public static string CurrentInstallDirectory()
    {
        string own = System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        if (File.Exists(System.IO.Path.Combine(own, "Graxify.exe")) && File.Exists(System.IO.Path.Combine(own, "Uninstall.exe"))) return own;
        return InstalledDirectory();
    }

    // Graxify windows running from this folder (they must close before their file can be replaced).
    public static List<Process> RunningCopies(string directory)
    {
        return RunningCopies(directory, "Graxify");
    }

    private static List<Process> RunningCopies(string directory, string name)
    {
        List<Process> running = new List<Process>();
        string target = System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, name + ".exe"));
        foreach (Process process in Process.GetProcessesByName(name))
        {
            try
            {
                if (String.Equals(process.MainModule.FileName, target, StringComparison.OrdinalIgnoreCase)) running.Add(process);
            }
            catch
            {
                // A process we may not inspect is not ours to close.
            }
        }
        return running;
    }

    // Asks the running copies to close (Graxify saves its settings when it closes) and waits a little.
    public static bool CloseRunningCopies(string directory)
    {
        return CloseRunningCopies(directory, "Graxify");
    }

    private static bool CloseRunningCopies(string directory, string name)
    {
        List<Process> running = RunningCopies(directory, name);
        foreach (Process process in running)
        {
            try { process.CloseMainWindow(); }
            catch { }
        }
        foreach (Process process in running)
        {
            try { process.WaitForExit(10000); }
            catch { }
        }
        return RunningCopies(directory, name).Count == 0;
    }

    public static void Install(string directory, bool desktopShortcut, Action<string> progress)
    {
        directory = System.IO.Path.GetFullPath(directory.Trim());
        Report(progress, "Closing Graxify…");
        if (!CloseRunningCopies(directory)) throw new IOException("Graxify is still running. Close it and try again.");

        Report(progress, "Copying files…");
        System.IO.Directory.CreateDirectory(directory);
        string exe = System.IO.Path.Combine(directory, "Graxify.exe");
        WriteResource("Graxify.exe", exe);
        WriteResource("LICENSE.txt", System.IO.Path.Combine(directory, "LICENSE.txt"));
        WriteResource("THIRD-PARTY-NOTICES.txt", System.IO.Path.Combine(directory, "THIRD-PARTY-NOTICES.txt"));
        string uninstaller = System.IO.Path.Combine(directory, "Uninstall.exe");
        string self = Assembly.GetExecutingAssembly().Location;
        if (!String.Equals(System.IO.Path.GetFullPath(self), uninstaller, StringComparison.OrdinalIgnoreCase))
            File.Copy(self, uninstaller, true);

        Report(progress, "Creating shortcuts…");
        System.IO.Directory.CreateDirectory(StartMenuFolder);
        CreateShortcut(System.IO.Path.Combine(StartMenuFolder, "Graxify.lnk"), exe, directory);
        string desktopLink = System.IO.Path.Combine(DesktopFolder, "Graxify.lnk");
        if (desktopShortcut)
        {
            System.IO.Directory.CreateDirectory(DesktopFolder);
            CreateShortcut(desktopLink, exe, directory);
        }
        else
        {
            DeleteShortcutTo(desktopLink, directory);
        }

        Report(progress, "Registering with Windows…");
        long bytes = Setup.InstalledFiles.Select(name => System.IO.Path.Combine(directory, name))
            .Where(File.Exists).Sum(path => new FileInfo(path).Length);
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryPath))
        {
            key.SetValue("DisplayName", Setup.AppName);
            key.SetValue("DisplayVersion", SetupInfo.Version);
            key.SetValue("Publisher", Setup.Publisher);
            key.SetValue("DisplayIcon", exe + ",0");
            key.SetValue("InstallLocation", directory);
            key.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall");
            key.SetValue("QuietUninstallString", "\"" + uninstaller + "\" /uninstall /S");
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            key.SetValue("EstimatedSize", (int)Math.Max(1, bytes / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            if (SetupInfo.ProjectUrl.Length > 0)
            {
                key.SetValue("URLInfoAbout", SetupInfo.ProjectUrl);
                key.SetValue("HelpLink", SetupInfo.ProjectUrl);
            }
        }
        RemoveOldName(directory, progress);
        Report(progress, "Done.");
    }

    // Graxify was called Graxear before 1.3.0. An install under the old name is removed (program files, shortcuts and
    // its "Installed apps" entry); its settings stay, and Graxify copies them to its own folder when it starts.
    private static void RemoveOldName(string newDirectory, Action<string> progress)
    {
        string oldKey = Setup.TestRoot != null ? @"Software\GraxifySetupTest\Uninstall\Graxear" : @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Graxear";
        string oldDirectory;
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(oldKey))
                oldDirectory = key == null ? null : key.GetValue("InstallLocation") as string;
        }
        catch
        {
            return;
        }
        if (String.IsNullOrEmpty(oldDirectory)) return;
        try
        {
            Report(progress, "Removing the old Graxear…");
            if (Directory.Exists(oldDirectory))
            {
                CloseRunningCopies(oldDirectory, "Graxear");
                DeleteShortcutTo(System.IO.Path.Combine(StartMenuFolder, "Graxear.lnk"), oldDirectory);
                DeleteShortcutTo(System.IO.Path.Combine(DesktopFolder, "Graxear.lnk"), oldDirectory);
                bool same = String.Equals(System.IO.Path.GetFullPath(oldDirectory).TrimEnd('\\'),
                    System.IO.Path.GetFullPath(newDirectory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                string[] files = same ? new[] { "Graxear.exe" } : new[] { "Graxear.exe", "LICENSE.txt", "THIRD-PARTY-NOTICES.txt", "Uninstall.exe" };
                foreach (string name in files)
                {
                    string path = System.IO.Path.Combine(oldDirectory, name);
                    try { if (File.Exists(path)) File.Delete(path); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                if (!same) TryRemoveEmptyFolder(oldDirectory);
            }
            using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(System.IO.Path.GetDirectoryName(oldKey), true))
            {
                if (parent != null) parent.DeleteSubKeyTree("Graxear", false);
            }
        }
        catch (Exception)
        {
            // The new install works anyway; the old one can still be removed from Windows settings.
        }
    }

    public static void Uninstall(string directory, bool purge, Action<string> progress)
    {
        if (directory == null) throw new DirectoryNotFoundException("Graxify is not installed.");
        Report(progress, "Closing Graxify…");
        if (!CloseRunningCopies(directory)) throw new IOException("Graxify is still running. Close it and try again.");

        Report(progress, "Removing shortcuts…");
        DeleteShortcutTo(System.IO.Path.Combine(StartMenuFolder, "Graxify.lnk"), directory);
        DeleteShortcutTo(System.IO.Path.Combine(DesktopFolder, "Graxify.lnk"), directory);

        Report(progress, "Removing files…");
        string self = System.IO.Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
        bool removeSelfLater = false;
        foreach (string name in Setup.InstalledFiles)
        {
            string path = System.IO.Path.Combine(directory, name);
            if (String.Equals(System.IO.Path.GetFullPath(path), self, StringComparison.OrdinalIgnoreCase))
            {
                removeSelfLater = true;
                continue;
            }
            if (File.Exists(path)) File.Delete(path);
        }
        if (purge)
        {
            Report(progress, "Deleting settings and playlists…");
            DeleteFolder(UserDataFolder);
            DeleteFolder(System.IO.Path.Combine(directory, "Graxify-data"));
            string marker = System.IO.Path.Combine(directory, "portable.txt");
            if (File.Exists(marker)) File.Delete(marker);
        }

        using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(System.IO.Path.GetDirectoryName(RegistryPath), true))
        {
            if (parent != null) parent.DeleteSubKeyTree("Graxify", false);
        }
        if (Setup.TestRoot != null) Registry.CurrentUser.DeleteSubKeyTree(@"Software\GraxifySetupTest", false);

        if (removeSelfLater) DeleteAfterExit(self, directory);
        else TryRemoveEmptyFolder(directory);
        Report(progress, "Done.");
    }

    private static void Report(Action<string> progress, string text)
    {
        if (progress != null) progress(text);
    }

    private static void WriteResource(string name, string path)
    {
        using (Stream source = Setup.Resource(name))
        {
            if (source == null) throw new FileNotFoundException("The installer is missing " + name + ".");
            string temporary = path + ".new";
            using (FileStream target = File.Create(temporary)) source.CopyTo(target);
            if (File.Exists(path)) File.Delete(path);
            File.Move(temporary, path);
        }
    }

    private static void CreateShortcut(string linkPath, string target, string workingDirectory)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(shellType);
        try
        {
            dynamic link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
            try
            {
                link.TargetPath = target;
                link.WorkingDirectory = workingDirectory;
                link.Description = "Graxify music player";
                link.IconLocation = target + ",0";
                link.Save();
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    // Only removes a shortcut that points into this install, never one the user made for something else.
    private static void DeleteShortcutTo(string linkPath, string directory)
    {
        if (!File.Exists(linkPath)) return;
        string target = ShortcutTarget(linkPath);
        if (target == null || target.StartsWith(directory.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            File.Delete(linkPath);
    }

    public static string ShortcutTarget(string linkPath)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(shellType);
        try
        {
            dynamic link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
            try { return (string)link.TargetPath; }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void DeleteFolder(string folder)
    {
        if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true);
    }

    private static void TryRemoveEmptyFolder(string folder)
    {
        try
        {
            if (System.IO.Directory.Exists(folder) && !System.IO.Directory.EnumerateFileSystemEntries(folder).Any())
                System.IO.Directory.Delete(folder);
        }
        catch
        {
        }
    }

    // A running program cannot delete its own file, so a hidden command prompt does it a moment after we exit.
    private static void DeleteAfterExit(string file, string folder)
    {
        string command = "/d /c ping 127.0.0.1 -n 3 >nul & del /f /q \"" + file + "\" & rmdir \"" + folder + "\" 2>nul";
        ProcessStartInfo start = new ProcessStartInfo("cmd.exe", command)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = System.IO.Path.GetTempPath()
        };
        Process.Start(start);
    }
}

// ───────────────────────────── The window ─────────────────────────────

internal sealed class SetupWindow : Window
{
    private static readonly Brush Accent = Make("#ACB2ED");
    private readonly bool uninstall;
    private TextBox folderBox;
    private CheckBox desktopBox;
    private CheckBox launchBox;
    private CheckBox purgeBox;
    private TextBlock statusText;
    private Button primaryButton;
    private Button cancelButton;
    private StackPanel options;
    private bool finished;

    public SetupWindow(bool uninstall)
    {
        this.uninstall = uninstall;
        Title = uninstall ? "Uninstall Graxify" : "Graxify Setup";
        Width = 540;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Make("#171A1D");
        Foreground = Make("#E8EAEC");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        ImageSource icon = LoadIcon(256);
        if (icon != null) Icon = LoadIcon(32);
        Content = Build(icon);
        PreviewKeyDown += delegate(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.Escape) Close();
        };
    }

    private UIElement Build(ImageSource icon)
    {
        DockPanel root = new DockPanel();

        Border header = new Border { Background = Make("#1E2226"), Padding = new Thickness(26, 22, 26, 20) };
        DockPanel.SetDock(header, Dock.Top);
        StackPanel headerRow = new StackPanel { Orientation = Orientation.Horizontal };
        header.Child = headerRow;
        if (icon != null)
        {
            Image logo = new Image { Source = icon, Width = 56, Height = 56, Margin = new Thickness(0, 0, 16, 0), Clip = new RectangleGeometry(new Rect(0, 0, 56, 56), 12, 12) };
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            headerRow.Children.Add(logo);
        }
        StackPanel titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Text(uninstall ? "Uninstall Graxify" : "Graxify", 22, "#F3F4F4", FontWeights.Bold));
        string installed = Installer.InstalledVersion();
        string subtitle;
        if (uninstall) subtitle = "Remove Graxify from this PC";
        else if (installed == null) subtitle = "Version " + SetupInfo.Version + "  ·  music player for Windows";
        else if (installed == SetupInfo.Version) subtitle = "Version " + SetupInfo.Version + " is already installed  ·  reinstall";
        else subtitle = "Update from version " + installed + " to " + SetupInfo.Version;
        titles.Children.Add(Text(subtitle, 12, "#8A9399", null));
        headerRow.Children.Add(titles);
        root.Children.Add(header);

        Border footer = new Border { Background = Make("#1E2226"), Padding = new Thickness(26, 14, 26, 14) };
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel footerRow = new DockPanel();
        footer.Child = footerRow;
        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        cancelButton = MakeButton("Cancel", "#2A2F33", "#DDE1E3");
        cancelButton.Click += delegate { Close(); };
        primaryButton = MakeButton(uninstall ? "Uninstall" : installed == null ? "Install" : "Update", uninstall ? "#E06C6C" : "#ACB2ED", uninstall ? "#1A0D0D" : "#17182D");
        primaryButton.FontWeight = FontWeights.SemiBold;
        primaryButton.Margin = new Thickness(8, 0, 0, 0);
        primaryButton.IsDefault = true;
        primaryButton.Click += delegate { Run(); };
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(primaryButton);
        footerRow.Children.Add(buttons);
        statusText = Text("", 12, "#8A9399", null);
        statusText.VerticalAlignment = VerticalAlignment.Center;
        statusText.TextWrapping = TextWrapping.Wrap;
        footerRow.Children.Add(statusText);
        root.Children.Add(footer);

        options = new StackPanel { Margin = new Thickness(26, 20, 26, 22) };
        root.Children.Add(options);
        if (uninstall)
        {
            TextBlock message = Text("Graxify will be removed from this PC. Your music files are not touched.", 13, "#C9CED1", null);
            message.TextWrapping = TextWrapping.Wrap;
            options.Children.Add(message);
            purgeBox = MakeCheckBox("Also delete my Graxify settings, playlists and favorites", false);
            purgeBox.Margin = new Thickness(0, 16, 0, 0);
            options.Children.Add(purgeBox);
            TextBlock where = Text(Installer.UserDataFolder, 11, "#6F787E", null);
            where.Margin = new Thickness(24, 2, 0, 0);
            where.TextWrapping = TextWrapping.Wrap;
            options.Children.Add(where);
        }
        else
        {
            options.Children.Add(Text("Install folder", 12, "#AEB4B8", FontWeights.SemiBold));
            DockPanel folderRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            Button browse = MakeButton("Browse…", "#2A2F33", "#DDE1E3");
            browse.Margin = new Thickness(8, 0, 0, 0);
            browse.Click += delegate { Browse(); };
            DockPanel.SetDock(browse, Dock.Right);
            folderRow.Children.Add(browse);
            folderBox = new TextBox
            {
                Text = Setup.Directory ?? Installer.DefaultDirectory(),
                Background = Make("#24292D"),
                Foreground = Make("#E8EAEC"),
                BorderBrush = Make("#343A40"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                CaretBrush = Accent,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            folderRow.Children.Add(folderBox);
            options.Children.Add(folderRow);
            desktopBox = MakeCheckBox("Create a desktop shortcut", Setup.Desktop);
            desktopBox.Margin = new Thickness(0, 16, 0, 0);
            options.Children.Add(desktopBox);
            launchBox = MakeCheckBox("Start Graxify when setup is done", true);
            launchBox.Margin = new Thickness(0, 8, 0, 0);
            options.Children.Add(launchBox);
            TextBlock note = Text("Installs for your Windows account only, so no administrator rights are needed. Your settings and playlists are kept when you update.", 11.5, "#7C858B", null);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 16, 0, 0);
            options.Children.Add(note);
        }
        return root;
    }

    private void Browse()
    {
        using (Forms.FolderBrowserDialog dialog = new Forms.FolderBrowserDialog())
        {
            dialog.Description = "Choose where to install Graxify. A Graxify folder is added if needed.";
            dialog.ShowNewFolderButton = true;
            if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
            string chosen = dialog.SelectedPath;
            if (!String.Equals(System.IO.Path.GetFileName(chosen.TrimEnd('\\')), "Graxify", StringComparison.OrdinalIgnoreCase))
                chosen = System.IO.Path.Combine(chosen, "Graxify");
            folderBox.Text = chosen;
        }
    }

    private void Run()
    {
        if (finished)
        {
            Close();
            return;
        }
        string directory = uninstall ? Installer.CurrentInstallDirectory() : folderBox.Text.Trim();
        if (!uninstall && !IsUsableFolder(directory))
        {
            ShowStatus("Choose a full folder path, for example " + Installer.DefaultDirectory(), true);
            return;
        }
        if (uninstall && directory == null)
        {
            ShowStatus("Graxify does not seem to be installed.", true);
            return;
        }
        if (Installer.RunningCopies(directory).Count > 0)
        {
            MessageBoxResult answer = MessageBox.Show(this,
                "Graxify is running. Close it now? Your settings are saved first.",
                Title, MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer != MessageBoxResult.OK) return;
        }
        bool purge = purgeBox != null && purgeBox.IsChecked == true;
        bool desktop = desktopBox != null && desktopBox.IsChecked == true;
        bool launch = launchBox != null && launchBox.IsChecked == true;
        primaryButton.IsEnabled = false;
        cancelButton.IsEnabled = false;
        options.IsEnabled = false;
        Cursor = Cursors.Wait;
        Thread worker = new Thread(delegate()
        {
            Exception error = null;
            try
            {
                Action<string> progress = delegate(string text) { Dispatcher.BeginInvoke(new Action(delegate { ShowStatus(text, false); })); };
                if (uninstall) Installer.Uninstall(directory, purge, progress);
                else Installer.Install(directory, desktop, progress);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            Dispatcher.BeginInvoke(new Action(delegate { Finish(error, directory, launch); }));
        });
        worker.IsBackground = true;
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    private void Finish(Exception error, string directory, bool launch)
    {
        Cursor = null;
        if (error != null)
        {
            ShowStatus(error.Message, true);
            primaryButton.IsEnabled = true;
            cancelButton.IsEnabled = true;
            options.IsEnabled = true;
            return;
        }
        finished = true;
        primaryButton.IsEnabled = true;
        primaryButton.Content = "Close";
        primaryButton.Background = Accent;
        primaryButton.Foreground = Make("#17182D");
        cancelButton.Visibility = Visibility.Collapsed;
        ShowStatus(uninstall ? "Graxify was removed." : "Graxify is installed. Find it in the Start menu.", false);
        statusText.Foreground = Make("#CCD1F9");
        if (!uninstall && launch)
        {
            try
            {
                Process.Start(new ProcessStartInfo(System.IO.Path.Combine(directory, "Graxify.exe")) { WorkingDirectory = directory });
                Close();
            }
            catch (Exception ex)
            {
                ShowStatus(ex.Message, true);
            }
        }
    }

    private static bool IsUsableFolder(string directory)
    {
        try
        {
            return directory.Length > 3 && System.IO.Path.IsPathRooted(directory) && System.IO.Path.GetFullPath(directory).Length > 3;
        }
        catch
        {
            return false;
        }
    }

    private void ShowStatus(string text, bool problem)
    {
        statusText.Text = text;
        statusText.Foreground = Make(problem ? "#F0A0A0" : "#8A9399");
    }

    private static ImageSource LoadIcon(int size)
    {
        try
        {
            using (Stream stream = Setup.Resource("AppIcon.ico"))
            {
                if (stream == null) return null;
                BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame best = decoder.Frames.OrderBy(frame => Math.Abs(frame.PixelWidth - size)).First();
                best.Freeze();
                return best;
            }
        }
        catch
        {
            return null;
        }
    }

    private static Brush Make(string color)
    {
        Brush brush = (Brush)new BrushConverter().ConvertFromString(color);
        brush.Freeze();
        return brush;
    }

    private static TextBlock Text(string text, double size, string color, FontWeight? weight)
    {
        TextBlock block = new TextBlock { Text = text, FontSize = size, Foreground = Make(color) };
        if (weight.HasValue) block.FontWeight = weight.Value;
        return block;
    }

    private static CheckBox MakeCheckBox(string text, bool isChecked)
    {
        return new CheckBox
        {
            Content = text,
            IsChecked = isChecked,
            Foreground = Make("#DDE1E3"),
            FontSize = 13,
            Cursor = Cursors.Hand,
            VerticalContentAlignment = VerticalAlignment.Center
        };
    }

    private static Button MakeButton(string text, string background, string foreground)
    {
        Button button = new Button
        {
            Content = text,
            Background = Make(background),
            Foreground = Make(foreground),
            Padding = new Thickness(18, 7, 18, 7),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            FocusVisualStyle = null
        };
        FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        ControlTemplate template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
        template.Triggers.Add(hover);
        Trigger disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
        template.Triggers.Add(disabled);
        button.Template = template;
        return button;
    }
}

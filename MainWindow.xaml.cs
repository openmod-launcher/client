using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Reloaded.Memory;
using Reloaded.Memory.Sigscan;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Microsoft.Win32;


namespace OpenMod
{
    public partial class MainWindow : Window
    {
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int WM_HOTKEY = 0x0312;

        private static readonly string[] BlockedAntiCheatProcesses = new[]
        {
            "EasyAntiCheat",
            "EasyAntiCheat_EOS",
            "BEService",
            "BEDaisy",
            "vgc",
            "vgtray",
            "PnkBstrA",
            "PnkBstrB",
            "GameMon",
            "GameMon64",
            "xxd-0.xem",
            "xhunter1",
            "FACEITClient",
            "eseaclient"
        };

        private static readonly string[] BlockedMultiplayerExecutables = new[]
        {
            "cs2",
            "dota2",
            "valorant",
            "valorant-win64-shipping",
            "r5apex",
            "fortniteclient-win64-shipping",
            "cod",
            "overwatch",
            "rainbowsix",
            "destiny2",
            "rustclient",
            "escapefromtarkov",
            "helldivers2"
        };

        ExternalMemory? externalMemory;
        Process targetProcess;
        DispatcherTimer freezeTimer;

        List<TrainerData> allTrainers = new List<TrainerData>();
        TrainerData currentTrainer;
        bool isAttached = false;
        Dictionary<int, CheatItem> hotkeyMap = new Dictionary<int, CheatItem>();
        IntPtr windowHandle;

        public MainWindow()
        {
            InitializeComponent();
            SetupFreezeTimer();
            LoadAllTrainers();
        }

        private void SetupFreezeTimer()
        {
            freezeTimer = new DispatcherTimer();
            freezeTimer.Interval = TimeSpan.FromMilliseconds(50);
            freezeTimer.Tick += FreezeTimer_Tick;
            freezeTimer.Start();
        }

        private void FreezeTimer_Tick(object sender, EventArgs e)
        {
            if (!isAttached || externalMemory == null || targetProcess == null || currentTrainer?.cheats == null)
                return;

            if (targetProcess.HasExited)
            {
                DisconnectGame("Game closed.");
                return;
            }

            foreach (var cheat in currentTrainer.cheats)
            {
                if (!cheat.IsActive || !string.IsNullOrWhiteSpace(cheat.aob) || cheat.mode?.ToLower() == "add")
                    continue;

                try
                {
                    nuint address = ResolvePointerChain(cheat.address);
                    if (address == 0) continue;

                    WriteCheatValue(address, cheat.type, cheat.value);
                }
                catch { }
            }
        }
        private bool ApplyAoBCheat(CheatItem cheat, bool enable)
        {
            try
            {
                if (!enable)
                {
                    if (cheat.PatchedAddress != 0 && cheat.OriginalBytes != null)
                    {
                        externalMemory.Value.WriteRaw(cheat.PatchedAddress, cheat.OriginalBytes);
                        cheat.PatchedAddress = 0;
                    }
                    return true;
                }

                if (string.IsNullOrWhiteSpace(cheat.patch))
                {
                    StatusText.Text = $"Missing 'patch' bytes for: {cheat.name}";
                    StatusText.Foreground = Brushes.OrangeRed;
                    return false;
                }

                var mainModule = targetProcess.MainModule;
                nuint moduleBase = (nuint)(ulong)mainModule.BaseAddress;
                int moduleSize = mainModule.ModuleMemorySize;

                byte[] moduleBytes = externalMemory.Value.ReadRaw(moduleBase, moduleSize);
                using var scanner = new Scanner(moduleBytes);
                var result = scanner.FindPattern(cheat.aob);

                if (!result.Found)
                {
                    StatusText.Text = $"AoB pattern not found for: {cheat.name}";
                    StatusText.Foreground = Brushes.OrangeRed;
                    return false;
                }

                nuint targetAddr = moduleBase + (nuint)result.Offset;
                byte[] patchBytes = ParseHexBytes(cheat.patch);

                cheat.OriginalBytes = externalMemory.Value.ReadRaw(targetAddr, patchBytes.Length);
                cheat.PatchedAddress = targetAddr;

                externalMemory.Value.WriteRaw(targetAddr, patchBytes);
                return true;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"AoB Error: {ex.Message}";
                StatusText.Foreground = Brushes.OrangeRed;
                return false;
            }
        }

        private void TriggerInstantAdd(CheatItem cheat)
        {
            try
            {
                nuint finalAddr = ResolvePointerChain(cheat.address);
                if (finalAddr == 0)
                {
                    StatusText.Text = "Could not resolve pointer chain!";
                    StatusText.Foreground = Brushes.OrangeRed;
                    return;
                }

                int currentVal = externalMemory.Value.Read<int>(finalAddr);
                int newVal = currentVal + cheat.amount;
                externalMemory.Value.Write(finalAddr, newVal);

                PlayChime(true);
                StatusText.Text = $"{cheat.name} → New Value: {newVal:N0}";
                StatusText.Foreground = Brushes.LightGreen;

            }
            catch (Exception ex)
            {
                StatusText.Text = $"Add Error: {ex.Message}";
                StatusText.Foreground = Brushes.OrangeRed;
            }
        }

        private byte[] ParseHexBytes(string hexString)
        {
            if (string.IsNullOrWhiteSpace(hexString)) return Array.Empty<byte>();
            return hexString.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(b => byte.Parse(b, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
                            .ToArray();
        }

        private nuint ResolvePointerChain(string chainStr)
        {
            if (string.IsNullOrWhiteSpace(chainStr)) return 0;

            string[] parts = chainStr.Split(',');
            nuint currentAddr = ResolveAddress(parts[0]);
            if (currentAddr == 0) return 0;

            for (int i = 1; i < parts.Length; i++)
            {
                uint pointerVal = externalMemory.Value.Read<uint>(currentAddr);
                if (pointerVal == 0) return 0;

                string cleanOffset = parts[i].Trim().ToLower().Replace("0x", "");
                uint offset = uint.Parse(cleanOffset, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                currentAddr = pointerVal + offset;
            }

            return currentAddr;
        }

        private nuint ResolveAddress(string addressStr)
        {
            if (string.IsNullOrWhiteSpace(addressStr)) return 0;
            addressStr = addressStr.Trim().ToLower();

            if (addressStr.StartsWith("base+"))
            {
                string hexPart = addressStr.Substring(5).Replace("0x", "");
                if (ulong.TryParse(hexPart, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong offset))
                {
                    ulong baseAddr = (ulong)targetProcess.MainModule.BaseAddress;
                    return (nuint)(baseAddr + offset);
                }
            }
            else
            {
                string hexPart = addressStr.Replace("0x", "");
                if (ulong.TryParse(hexPart, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong directAddr))
                {
                    return (nuint)directAddr;
                }
            }

            return 0;
        }

        private void WriteCheatValue(nuint address, string type, string valueStr)
        {
            string dataType = type?.ToLower() ?? "int";

            if (dataType == "int" && int.TryParse(valueStr, out int intVal))
                externalMemory.Value.Write(address, intVal);
            else if (dataType == "float" && float.TryParse(valueStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float floatVal))
                externalMemory.Value.Write(address, floatVal);
            else if (dataType == "byte" && byte.TryParse(valueStr, out byte byteVal))
                externalMemory.Value.Write(address, byteVal);
        }

        private string CheckAntiCheatSafety(string targetProcName)
        {
            string cleanTarget = targetProcName.Trim().ToLower().Replace(".exe", "");

            if (BlockedMultiplayerExecutables.Contains(cleanTarget))
            {
                return $"Blocked: {targetProcName}.exe is a protected multiplayer game.";
            }

            var runningNames = Process.GetProcesses()
                                      .Select(p => p.ProcessName.ToLower())
                                      .ToHashSet();

            foreach (string ac in BlockedAntiCheatProcesses)
            {
                if (runningNames.Contains(ac.ToLower()))
                {
                    return $"Safety Lock: Active anti-cheat detected ({ac}). Close it before attaching.";
                }
            }

            return null;
        }
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            windowHandle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(windowHandle)?.AddHook(HwndHook);

            if (currentTrainer != null)
                RegisterTrainerHotkeys();
        }

        private void LoadAllTrainers()
        {
            string trainersFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "trainers");
            Directory.CreateDirectory(trainersFolder);

            foreach (string file in Directory.GetFiles(trainersFolder, "*.json"))
            {
                try
                {
                    string json = File.ReadAllText(file);
                    var trainer = JsonSerializer.Deserialize<TrainerData>(json);
                    if (trainer != null)
                        allTrainers.Add(trainer);
                }
                catch { }
            }

            DetectInstalledSteamGames();

            GamesSidebar.ItemsSource = allTrainers;
            if (allTrainers.Count > 0)
                GamesSidebar.SelectedIndex = 0;


            GamesSidebar.ItemsSource = allTrainers;
            if (allTrainers.Count > 0)
                GamesSidebar.SelectedIndex = 0;
        }

        private void DetectInstalledSteamGames()
        {
            try
            {
                // 1. Find Steam's main install path from the Windows Registry
                string steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                                ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;

                if (string.IsNullOrWhiteSpace(steamPath) || !Directory.Exists(steamPath))
                    return;

                var libraryFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steamPath };

                // 2. Parse libraryfolders.vdf to catch games installed on D:\, E:\, etc.
                string vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdfPath))
                {
                    string vdfText = File.ReadAllText(vdfPath);
                    foreach (Match match in Regex.Matches(vdfText, "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string libPath = match.Groups[1].Value.Replace("\\\\", "\\");
                        if (Directory.Exists(libPath))
                            libraryFolders.Add(libPath);
                    }
                }

                // 3. Collect all installed AppIDs and game folder/display names from appmanifest_*.acf
                var installedAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var installedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (string folder in libraryFolders)
                {
                    string steamAppsDir = Path.Combine(folder, "steamapps");
                    if (!Directory.Exists(steamAppsDir)) continue;

                    foreach (string acfFile in Directory.GetFiles(steamAppsDir, "appmanifest_*.acf"))
                    {
                        string acf = File.ReadAllText(acfFile);
                        var idMatch = Regex.Match(acf, "\"appid\"\\s+\"(\\d+)\"");
                        var nameMatch = Regex.Match(acf, "\"name\"\\s+\"([^\"]+)\"");
                        var dirMatch = Regex.Match(acf, "\"installdir\"\\s+\"([^\"]+)\"");

                        if (idMatch.Success) installedAppIds.Add(idMatch.Groups[1].Value);
                        if (nameMatch.Success) installedNames.Add(nameMatch.Groups[1].Value);
                        if (dirMatch.Success) installedNames.Add(dirMatch.Groups[1].Value);
                    }
                }

                // 4. Mark matching trainers as Installed and sort them to the top of the sidebar
                foreach (var trainer in allTrainers)
                {
                    bool matchedById = !string.IsNullOrWhiteSpace(trainer.steamAppId) && installedAppIds.Contains(trainer.steamAppId.Trim());
                    bool matchedByName = installedNames.Any(n =>
                        n.Equals(trainer.gameName, StringComparison.OrdinalIgnoreCase) ||
                        n.Contains(trainer.processName, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrWhiteSpace(trainer.gameName) && trainer.gameName.StartsWith(n, StringComparison.OrdinalIgnoreCase)));

                    trainer.IsInstalled = matchedById || matchedByName;
                }

                allTrainers = allTrainers.OrderByDescending(t => t.IsInstalled).ThenBy(t => t.gameName).ToList();
            }
            catch { }
        }

        private async void SyncButton_Click(object sender, RoutedEventArgs e)
        {
            string owner = "openmod-launcher";
            string repo = "trainers";
            string host = "api" + "." + "github" + "." + "com";
            string githubApiUrl = $"https://{host}/repos/{owner}/{repo}/contents/trainers";

            SyncButton.IsEnabled = false;
            SyncButton.Content = "Syncing...";
            StatusText.Text = "Checking GitHub for community trainers...";
            StatusText.Foreground = Brushes.LightSkyBlue;

            try
            {
                using HttpClient client = new HttpClient();
                client.DefaultRequestHeaders.Add("User-Agent", "OpenMod-Client");

                string responseJson = await client.GetStringAsync(githubApiUrl);
                var files = JsonSerializer.Deserialize<GitHubFileItem[]>(responseJson);

                string trainersFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "trainers");
                Directory.CreateDirectory(trainersFolder);

                int downloadedCount = 0;

                if (files != null)
                {
                    foreach (var file in files)
                    {
                        if (file.name != null && file.name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(file.download_url))
                        {
                            string fileContent = await client.GetStringAsync(file.download_url);
                            string savePath = Path.Combine(trainersFolder, file.name);
                            await File.WriteAllTextAsync(savePath, fileContent);
                            downloadedCount++;
                        }
                    }
                }

                allTrainers.Clear();
                GamesSidebar.ItemsSource = null;
                LoadAllTrainers();

                StatusText.Text = $"Synced {downloadedCount} trainer(s) from GitHub!";
                StatusText.Foreground = Brushes.LightGreen;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Sync failed: {ex.Message}";
                StatusText.Foreground = Brushes.OrangeRed;
            }
            finally
            {
                SyncButton.IsEnabled = true;
                SyncButton.Content = "↻ Sync Community Trainers";
            }
        }

        private void GamesSidebar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GamesSidebar.SelectedItem is TrainerData selected)
            {
                if (currentTrainer?.cheats != null)
                {
                    foreach (var c in currentTrainer.cheats) c.IsActive = false;
                }

                currentTrainer = selected;
                DisconnectGame($"Target: {currentTrainer.processName}.exe (Not Attached)");
                GameTitleText.Text = currentTrainer.gameName;
                CheatsList.ItemsSource = currentTrainer.cheats;

                if (windowHandle != IntPtr.Zero)
                    RegisterTrainerHotkeys();
            }
        }

        private void DisconnectGame(string message)
        {
            isAttached = false;
            externalMemory = null;
            targetProcess = null;

            StatusText.Text = message;
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170));
            AttachButton.Content = "Attach Game";
            AttachButton.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
        }

        private void RegisterTrainerHotkeys()
        {
            foreach (int id in hotkeyMap.Keys)
                UnregisterHotKey(windowHandle, id);
            hotkeyMap.Clear();

            if (currentTrainer?.cheats == null) return;

            for (int i = 0; i < currentTrainer.cheats.Length; i++)
            {
                var cheat = currentTrainer.cheats[i];
                if (Enum.TryParse(cheat.hotkey, true, out Key wpfKey))
                {
                    uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(wpfKey);
                    int hotkeyId = 9000 + i;

                    if (RegisterHotKey(windowHandle, hotkeyId, 0, virtualKey))
                        hotkeyMap[hotkeyId] = cheat;
                }
            }
        }
        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && hotkeyMap.TryGetValue(wParam.ToInt32(), out CheatItem cheat))
            {
                if (!isAttached)
                {
                    StatusText.Text = "Click 'Attach Game' before using hotkeys!";
                    StatusText.Foreground = Brushes.OrangeRed;
                }
                else if (cheat.mode?.ToLower() == "add")
                {
                    TriggerInstantAdd(cheat);
                }
                else
                {
                    cheat.IsActive = !cheat.IsActive;
                }
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void AttachButton_Click(object sender, RoutedEventArgs e)
        {
            if (currentTrainer == null) return;

            string safetyWarning = CheckAntiCheatSafety(currentTrainer.processName);
            if (safetyWarning != null)
            {
                StatusText.Text = safetyWarning;
                StatusText.Foreground = Brushes.OrangeRed;
                return;
            }

            Process[] processes = Process.GetProcessesByName(currentTrainer.processName);
            if (processes.Length == 0)
            {
                StatusText.Text = $"Open {currentTrainer.processName}.exe first!";
                StatusText.Foreground = Brushes.OrangeRed;
                return;
            }

            targetProcess = processes[0];
            externalMemory = new ExternalMemory(targetProcess);
            isAttached = true;

            StatusText.Text = $"Connected to {currentTrainer.processName}.exe (PID: {targetProcess.Id})";
            StatusText.Foreground = Brushes.LightGreen;
            AttachButton.Content = "Connected";
            AttachButton.Background = new SolidColorBrush(Color.FromRgb(16, 185, 129));
        }

        private void CheatToggle_Changed(object sender, RoutedEventArgs e)
        {
            var checkbox = sender as CheckBox;
            var cheat = checkbox?.Tag as CheatItem;
            if (cheat == null) return;

            if (!isAttached)
            {
                cheat.IsActive = false;
                StatusText.Text = "Click 'Attach Game' before toggling cheats!";
                StatusText.Foreground = Brushes.OrangeRed;
                return;
            }

            if (cheat.mode?.ToLower() == "add")
            {
                cheat.IsActive = false;
                TriggerInstantAdd(cheat);
                return;
            }

            HandleCheatActivation(cheat);
        }

        private void ActionCheatButton_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var cheat = button?.Tag as CheatItem;
            if (cheat == null) return;

            if (!isAttached)
            {
                StatusText.Text = "Click 'Attach Game' before triggering cheats!";
                StatusText.Foreground = Brushes.OrangeRed;
                return;
            }

            TriggerInstantAdd(cheat);
        }

        private void PlayChime(bool enabled)
        {
            Task.Run(() =>
            {
                try
                {
                    if (enabled)
                    {
                        // Rising two-tone chime (ON / +Add)
                        Console.Beep(587, 70); // D5
                        Console.Beep(880, 90); // A5
                    }
                    else
                    {
                        // Falling two-tone chime (OFF)
                        Console.Beep(659, 70); // E5
                        Console.Beep(440, 90); // A4
                    }
                }
                catch { /* Ignore on systems without a beep driver */ }
            });
        }


        private void HandleCheatActivation(CheatItem cheat)
        {
            if (!string.IsNullOrWhiteSpace(cheat.aob))
            {
                bool success = ApplyAoBCheat(cheat, cheat.IsActive);
                if (!success)
                {
                    cheat.IsActive = false;
                    return;
                }
                PlayChime(cheat.IsActive);

                StatusText.Text = cheat.IsActive
                    ? $"Enabled: {cheat.name} ({cheat.hotkey})"
                    : $"Disabled: {cheat.name}";
                StatusText.Foreground = cheat.IsActive ? Brushes.LightGreen : Brushes.LightGray;

            }

            StatusText.Text = cheat.IsActive
                ? $"Enabled: {cheat.name} ({cheat.hotkey})"
                : $"Disabled: {cheat.name}";
            StatusText.Foreground = cheat.IsActive ? Brushes.LightGreen : Brushes.LightGray;
        }

        protected override void OnClosed(EventArgs e)
        {
            freezeTimer?.Stop();
            foreach (int id in hotkeyMap.Keys)
                UnregisterHotKey(windowHandle, id);
            base.OnClosed(e);
        }
    }

    public class TrainerData
    {
        public string gameName { get; set; }
        public string processName { get; set; }
        public string steamAppId { get; set; }
        public CheatItem[] cheats { get; set; }

        public bool IsInstalled { get; set; }
        public Visibility InstalledBadgeVisibility => IsInstalled ? Visibility.Visible : Visibility.Collapsed;
    }



public class CheatItem : INotifyPropertyChanged
    {
        public string name { get; set; }
        public string hotkey { get; set; }
        public string mode { get; set; }
        public string aob { get; set; }
        public string patch { get; set; }
        public string address { get; set; }
        public string type { get; set; }
        public string value { get; set; }
        public int amount { get; set; }

        public Visibility ToggleVisibility => mode?.ToLower() == "add" ? Visibility.Collapsed : Visibility.Visible;
        public Visibility ActionVisibility => mode?.ToLower() == "add" ? Visibility.Visible : Visibility.Collapsed;


        public nuint PatchedAddress { get; set; }
        public byte[] OriginalBytes { get; set; }

        private bool _isActive;
        public bool IsActive
        {
            get => _isActive;
            set
            {
                _isActive = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public class GitHubFileItem
    {
        public string name { get; set; }
        public string download_url { get; set; }
    }
}

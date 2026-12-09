using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using KjcBusinessHub.Application.Interfaces;
using KjcBusinessHub.UI.Updates;
using KjcBusinessHub.UI.ViewModels;

namespace KjcBusinessHub.UI.Views;

public partial class MainWindow : Window
{
    private static readonly TimeSpan StartupUpdateCheckDelay = TimeSpan.FromSeconds(5);

    private MainWindowViewModel? _viewModel;
    private ISettingsService? _settings;
    private UpdateService? _updateService;
    private TrayIcon? _trayIcon;
    private NativeMenuItem? _closeToTrayMenuItem;
    private bool _isQuitting;
    private bool _isTogglingCloseToTray;
    private bool _updateFlowInProgress;
    private bool _startupUpdateCheckStarted;

    public MainWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += OnClosed;
    }

    public void Configure(MainWindowViewModel viewModel, ISettingsService settings, UpdateService updateService)
    {
        _viewModel = viewModel;
        _settings = settings;
        _updateService = updateService;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        EnsureTrayIcon();
        _ = RunStartupUpdateFlowAsync();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_isQuitting || _settings is null)
        {
            return;
        }

        e.Cancel = true;

        if (WindowClosePolicy.Decide(_settings.CloseToSystemTray) == WindowCloseDecision.HideToTray)
        {
            HideToTray();
            return;
        }

        _ = RequestQuitAsync();
    }

    private async Task RequestQuitAsync()
    {
        if (!await ShowQuitConfirmationAsync())
        {
            return;
        }

        _isQuitting = true;
        Close();
    }

    private async Task<bool> ShowQuitConfirmationAsync()
    {
        var confirmWindow = new Window
        {
            Width = 360,
            Height = 150,
            CanResize = false,
            Title = "Confirm quit",
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildConfirmationDialogContent(),
        };

        if (Icon is not null)
        {
            confirmWindow.Icon = Icon;
        }

        var closeResult = false;
        if (confirmWindow.Content is StackPanel panel)
        {
            var yesButton = (Button)((StackPanel)panel.Children[1]).Children[0]!;
            var noButton = (Button)((StackPanel)panel.Children[1]).Children[1]!;

            yesButton.Click += (_, _) =>
            {
                closeResult = true;
                confirmWindow.Close();
            };
            noButton.Click += (_, _) => confirmWindow.Close();
        }

        await confirmWindow.ShowDialog(this);
        return closeResult;
    }

    private static StackPanel BuildConfirmationDialogContent() =>
        new()
        {
            Spacing = 18,
            Margin = new Thickness(18),
            Children =
            {
                new TextBlock
                {
                    Text = "Are you sure you want to quit KJC Business Hub?",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 14,
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children =
                    {
                        new Button { Content = "Yes", MinWidth = 80, Classes = { "accent" } },
                        new Button { Content = "No", MinWidth = 80 },
                    }
                }
            }
        };

    private void EnsureTrayIcon()
    {
        if (_trayIcon is not null || _settings is null)
        {
            return;
        }

        var icon = new WindowIcon(
            AssetLoader.Open(new Uri("avares://KjcBusinessHub.UI/Assets/kjcbusinesshub-tray.ico")));

        _closeToTrayMenuItem = new NativeMenuItem("Close to system tray")
        {
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = _settings.CloseToSystemTray,
        };
        _closeToTrayMenuItem.Click += OnToggleCloseToTrayClicked;

        var checkForUpdatesItem = new NativeMenuItem("Check for Updates");
        checkForUpdatesItem.Click += async (_, _) => await RunUpdateFlowAsync(InstalledChannel);

        var switchChannelItem = new NativeMenuItem(BuildSwitchChannelLabel());
        switchChannelItem.Click += async (_, _) => await RunUpdateFlowAsync(InstalledChannel.Other());

        var aboutItem = new NativeMenuItem("About");
        aboutItem.Click += async (_, _) => await ShowAboutDialogAsync();

        var quitItem = new NativeMenuItem("Quit");
        quitItem.Click += async (_, _) => await RequestQuitAsync();

        var menu = new NativeMenu
        {
            Items =
            {
                _closeToTrayMenuItem,
                new NativeMenuItemSeparator(),
                checkForUpdatesItem,
                switchChannelItem,
                aboutItem,
                new NativeMenuItemSeparator(),
                quitItem,
            }
        };

        _trayIcon = new TrayIcon
        {
            Icon = icon,
            ToolTipText = "KJC Business Hub",
            IsVisible = true,
            Menu = menu,
        };
        _trayIcon.Clicked += (_, _) => ToggleMainWindow();

        if (Avalonia.Application.Current is not null)
        {
            TrayIcon.SetIcons(Avalonia.Application.Current, new TrayIcons { _trayIcon });
        }
    }

    private void ToggleMainWindow()
    {
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            return;
        }

        HideToTray();
    }

    private void HideToTray()
    {
        WindowState = WindowState.Minimized;
        Hide();
    }

    private void OnToggleCloseToTrayClicked(object? sender, EventArgs e)
    {
        if (_settings is null || _closeToTrayMenuItem is null || _isTogglingCloseToTray)
        {
            return;
        }

        _isTogglingCloseToTray = true;
        try
        {
            _settings.CloseToSystemTray = _closeToTrayMenuItem.IsChecked;
            _settings.Save();
        }
        finally
        {
            _isTogglingCloseToTray = false;
        }
    }

    private async Task ShowAboutDialogAsync()
    {
        var aboutWindow = new Window
        {
            Width = 650,
            Height = 360,
            CanResize = false,
            Title = "About KJC Business Hub",
            WindowStartupLocation = IsVisible
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen,
        };

        aboutWindow.Content = BuildAboutDialogContent(aboutWindow);

        if (Icon is not null)
        {
            aboutWindow.Icon = Icon;
        }

        if (IsVisible)
        {
            await aboutWindow.ShowDialog(this);
            return;
        }

        aboutWindow.Show();
    }

    public Task ShowAboutDialogFromUiAsync() => ShowAboutDialogAsync();

    private UpdateChannel InstalledChannel => _updateService?.InstalledChannel ?? UpdateChannel.Stable;

    private string BuildSwitchChannelLabel() => $"Switch to {InstalledChannel.Other().ToDisplayName()} channel...";

    /// <summary>
    /// Startup check on the installed channel. Only ever prompts; nothing is applied unless the
    /// user says yes, and problems (offline, feed unavailable) are not reported at startup.
    /// </summary>
    private async Task RunStartupUpdateFlowAsync()
    {
        if (_startupUpdateCheckStarted || _updateService is null || !_updateService.IsAvailable)
        {
            return;
        }

        _startupUpdateCheckStarted = true;
        try
        {
            var failureNotice = _updateService.ResolvePendingUpdateAttempt();
            if (failureNotice is not null)
            {
                await ShowInformationDialogAsync("Update did not complete", failureNotice, IsVisible ? this : null);
            }

            await Task.Delay(StartupUpdateCheckDelay);
            if (_isQuitting)
            {
                return;
            }

            await RunUpdateFlowAsync(InstalledChannel, owner: IsVisible ? this : null, isStartupCheck: true);
        }
        catch
        {
            // A startup update check must never take the application down.
        }
    }

    private async Task RunUpdateFlowAsync(UpdateChannel channel, Window? owner = null, bool isStartupCheck = false)
    {
        if (_updateService is null || _updateFlowInProgress)
        {
            return;
        }

        _updateFlowInProgress = true;
        try
        {
            var title = channel == InstalledChannel
                ? "Check for Updates"
                : $"Switch to {channel.ToDisplayName()} channel";

            var result = await _updateService.CheckForUpdatesAsync(channel);
            var prompted = false;
            if (result.Status == UpdateCheckStatus.UpdateAvailable && result.Update is { } update)
            {
                prompted = true;
                if (!await ShowUpdateConfirmationAsync(title, result.Message, owner))
                {
                    return;
                }

                result = await _updateService.DownloadAndApplyUpdateAsync(update);
            }

            if (result.Status == UpdateCheckStatus.UpdateApplied || (isStartupCheck && !prompted))
            {
                return;
            }

            await ShowInformationDialogAsync(title, result.Message, owner);
        }
        finally
        {
            _updateFlowInProgress = false;
        }
    }

    private async Task<bool> ShowUpdateConfirmationAsync(string title, string message, Window? owner = null)
    {
        var confirmWindow = new Window
        {
            Width = 480,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            Title = title,
            WindowStartupLocation = owner is not null && owner.IsVisible
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen,
            Content = BuildUpdateConfirmationDialogContent(message),
        };

        if (Icon is not null)
        {
            confirmWindow.Icon = Icon;
        }

        var shouldUpdate = false;
        if (confirmWindow.Content is StackPanel panel &&
            panel.Children.OfType<StackPanel>().LastOrDefault() is { } buttonPanel)
        {
            var yesButton = (Button)buttonPanel.Children[0]!;
            var noButton = (Button)buttonPanel.Children[1]!;

            yesButton.Click += (_, _) =>
            {
                shouldUpdate = true;
                confirmWindow.Close();
            };
            noButton.Click += (_, _) => confirmWindow.Close();
        }

        if (owner is not null && owner.IsVisible)
        {
            await confirmWindow.ShowDialog(owner);
        }
        else if (IsVisible)
        {
            await confirmWindow.ShowDialog(this);
        }
        else
        {
            var closed = new TaskCompletionSource<bool>();
            confirmWindow.Closed += (_, _) => closed.TrySetResult(true);
            confirmWindow.Show();
            await closed.Task;
        }

        return shouldUpdate;
    }

    private static StackPanel BuildUpdateConfirmationDialogContent(string message) =>
        new()
        {
            Spacing = 18,
            Margin = new Thickness(18),
            Children =
            {
                new TextBlock
                {
                    Text = $"{message}{Environment.NewLine}{Environment.NewLine}Do you want to install it now? The application will restart.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 14,
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children =
                    {
                        new Button { Content = "Yes", MinWidth = 80, Classes = { "accent" } },
                        new Button { Content = "No", MinWidth = 80 },
                    }
                }
            }
        };

    private async Task ShowInformationDialogAsync(string title, string message, Window? owner = null)
    {
        var infoWindow = new Window
        {
            Width = 480,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            Title = title,
            WindowStartupLocation = owner is not null && owner.IsVisible
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen,
            Content = BuildInformationDialogContent(message),
        };

        if (Icon is not null)
        {
            infoWindow.Icon = Icon;
        }

        if (infoWindow.Content is StackPanel panel &&
            panel.Children.OfType<Button>().FirstOrDefault() is { } closeButton)
        {
            closeButton.Click += (_, _) => infoWindow.Close();
        }

        if (owner is not null && owner.IsVisible)
        {
            await infoWindow.ShowDialog(owner);
            return;
        }

        infoWindow.Show();
    }

    private static StackPanel BuildInformationDialogContent(string message) =>
        new()
        {
            Spacing = 18,
            Margin = new Thickness(18),
            Children =
            {
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 14,
                },
                new Button
                {
                    Content = "Close",
                    Width = 90,
                    HorizontalAlignment = HorizontalAlignment.Right,
                },
            }
        };

    private Panel BuildAboutDialogContent(Window aboutWindow)
    {
        var appFilePath = ResolveAppFilePath();
        var runtimeProfile = Program.RuntimeProfile;
        var appVersion = "N/A";
        var fileVersion = "N/A";
        var productVersion = "N/A";
        var copyright = "N/A";
        var buildDateTimeText = "N/A";

        if (!string.IsNullOrWhiteSpace(appFilePath) && File.Exists(appFilePath))
        {
            try
            {
                var versionInfo = FileVersionInfo.GetVersionInfo(appFilePath);
                if (!string.IsNullOrWhiteSpace(versionInfo.FileVersion))
                {
                    fileVersion = versionInfo.FileVersion;
                }

                if (!string.IsNullOrWhiteSpace(versionInfo.ProductVersion))
                {
                    productVersion = versionInfo.ProductVersion;
                }

                if (!string.IsNullOrWhiteSpace(versionInfo.LegalCopyright))
                {
                    copyright = versionInfo.LegalCopyright;
                }

                var buildDateTime = File.GetLastWriteTime(appFilePath);
                buildDateTimeText = buildDateTime.ToString("yyyy-MM-dd HH:mm:ss");
            }
            catch
            {
                // Keep N/A fallbacks if metadata cannot be read.
            }
        }

        var informationalVersion =
            typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            appVersion = informationalVersion;
        }
        else
        {
            appVersion = typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "N/A";
        }

        var updateChannel = _updateService is { IsAvailable: true } updateService
            ? updateService.InstalledChannel.ToDisplayName()
            : "N/A";

        var details = string.Join(Environment.NewLine, new[]
        {
            $"Application Version: {appVersion}",
            $"File Version: {fileVersion}",
            $"Product Version: {productVersion}",
            $"Copyright: {copyright}",
            $"Build Date/Time: {buildDateTimeText}",
            $"Update Channel: {updateChannel}",
            $"Application Path: {appFilePath}",
            $"Database Path: {runtimeProfile.DatabasePath}",
            $"Config Path: {runtimeProfile.SettingsPath}",
        });

        var checkForUpdatesButton = new Button
        {
            Content = "Check for Updates",
            MinWidth = 170,
        };
        checkForUpdatesButton.Click += async (_, _) => await RunUpdateFlowAsync(InstalledChannel, aboutWindow);

        var switchChannelButton = new Button
        {
            Content = BuildSwitchChannelLabel(),
            MinWidth = 220,
        };
        switchChannelButton.Click += async (_, _) => await RunUpdateFlowAsync(InstalledChannel.Other(), aboutWindow);

        var closeButton = new Button
        {
            Content = "Close",
            Width = 90,
        };
        closeButton.Click += (_, _) => aboutWindow.Close();

        var actionRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children =
            {
                checkForUpdatesButton,
                switchChannelButton,
                closeButton,
            }
        };
        DockPanel.SetDock(actionRow, Dock.Bottom);

        return new DockPanel
        {
            Margin = new Thickness(18),
            LastChildFill = true,
            Children =
            {
                actionRow,
                new StackPanel
                {
                    Spacing = 12,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "KJC Business Hub",
                            FontSize = 20,
                            FontWeight = FontWeight.SemiBold,
                        },
                        new TextBlock
                        {
                            Text = details,
                            TextWrapping = TextWrapping.Wrap,
                        }
                    }
                },
            }
        };
    }

    private static string ResolveAppFilePath()
    {
        if (!string.IsNullOrWhiteSpace(Environment.ProcessPath) && File.Exists(Environment.ProcessPath))
        {
            return Environment.ProcessPath;
        }

        var assemblyPath = typeof(MainWindow).Assembly.Location;
        if (!string.IsNullOrWhiteSpace(assemblyPath) && File.Exists(assemblyPath))
        {
            return assemblyPath;
        }

        var entryAssemblyPath = System.Reflection.Assembly.GetEntryAssembly()?.Location;
        if (!string.IsNullOrWhiteSpace(entryAssemblyPath) && File.Exists(entryAssemblyPath))
        {
            return entryAssemblyPath;
        }

        return string.Empty;
    }
}
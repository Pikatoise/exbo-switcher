using ExboSwitcher.Core;
using ExboSwitcher.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.ApplicationModel.Resources;
using Windows.System;
using WinRT;

namespace ExboSwitcher.App;

public sealed class ProfileRow(Profile profile, string? activeLabel = null)
{
    public Profile Value => profile;
    public string Name => profile.Name;
    public Visibility ActiveVisibility => activeLabel == null ? Visibility.Collapsed : Visibility.Visible;
    public string ActiveLabel => activeLabel ?? "";
    public string Star => profile.Favorite ? "★ " : "";
    public SolidColorBrush Marker => field ??= ProfileColorOption.BrushFor(profile.Color);
    public override string ToString() => Name;
}

public sealed class ProfileColorOption(ProfileColor color, string name)
{
    public string Name => name;
    public SolidColorBrush Marker => BrushFor(color);
    internal static SolidColorBrush BrushFor(ProfileColor value) => new(value switch
    {
        ProfileColor.Green => Windows.UI.Color.FromArgb(255, 67, 195, 142),
        ProfileColor.Amber => Windows.UI.Color.FromArgb(255, 240, 177, 78),
        ProfileColor.Red => Windows.UI.Color.FromArgb(255, 220, 91, 98),
        ProfileColor.Violet => Windows.UI.Color.FromArgb(255, 182, 136, 248),
        _ => Windows.UI.Color.FromArgb(255, 66, 182, 230)
    });
    public override string ToString() => Name;
}

public sealed partial class MainWindow : Window
{
    private readonly ResourceLoader resources = new();
    private readonly AccountService service;
    private bool processing;
    private bool busy
    {
        get => processing;
        set
        {
            processing = value;
            Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Progress.IsIndeterminate = value && systemSettings.AnimationsEnabled;
            Details.IsHitTestVisible = !value;
            MoreButton.IsEnabled = !value;
        }
    }
    private Profile? SelectedProfile => (Profiles.SelectedItem as ProfileRow)?.Value;
    private string T(string key)
    {
#if SYNTHETIC_DESKTOP
        if (key == "Local") return "Демо · Запуск лаунчера имитируется";
#endif
        return resources.GetString(key);
    }
    public string AddText => T("Add");
    public string FindText => T("Find");

    public MainWindow(AccountService service, PreferencesStore preferencesStore, ILauncherService launcher,
        IRegFileImporter importer, IRegFileExporter exporter, LauncherRestart restart, IRecoveryStore journal,
        StartupRegistration startup, EbxoSettings ebxo, Func<string, LauncherSettingsService> launcherSettings)
    {
        this.ebxo = ebxo;
        this.launcherSettings = launcherSettings;
        session = new ProfileSession(service, ebxo.ReadSettings);
        this.restart = restart;
        this.journal = journal;
        this.startup = startup;
        this.importer = importer;
        this.exporter = exporter;
        this.launcher = launcher;
        settingsModel = new SettingsViewModel(preferencesStore);
        this.service = service;
        catalog = new CatalogViewModel(service, T("ActiveProfile"));
        InitializeComponent();
        openings = new OpeningCoordinator(DispatcherQueue, ReloadAsync);
        catalog.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(CatalogViewModel.Rows)) Profiles.ItemsSource = catalog.Rows;
        };
        AppWindow.SetPresenter(presenter);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonForegroundColor = Microsoft.UI.Colors.White;
        AutoLogin.Content = T("AutoLogin");
        SwitchButton.Content = T("ApplyRoot");
        ManualButton.Content = new TextBlock { Text = T("ManualShort"), TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center };
        ToolTipService.SetToolTip(ManualButton, T("RefreshSessionHint"));
        RestartButton.Content = T("Restart");
        ImportButton.Content = T("ImportAction");
        NoteLabel.Text = T("Note");
        Status.Text = T("Local");
        Retry.Content = T("Retry");
        AutomationProperties.SetName(Favorite, T("Favorite"));
        AutomationProperties.SetName(ExportButton, T("ExportTitle"));
        ToolTipService.SetToolTip(ExportButton, T("ExportTitle"));
        AutomationProperties.SetName(AddButton, AddText);
        AutomationProperties.SetName(Profiles, T("Profiles"));
        AddButton.IsEnabled = false;
        SetupDesktop();
        EnableFileDrop();
        AutomationProperties.SetName(MoreButton, T("More"));
        ToolTipService.SetToolTip(MoreButton, T("More"));
        bool externalFocus = false;
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
            {
                externalFocus = !dialogOpen && !busy && !minimized && AppWindow.IsVisible;
                return;
            }
            // Check before queuing: dialogOpen can be reset before the callback runs.
            bool reload = (externalFocus || session.PendingManual != null) && !dialogOpen && !checkingOpen && !busy;
            externalFocus = false;
            if (reload) QueueReload(opening: false);
        };
    }

    private async void LoadedWindow(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, Root))
        {
            await LoadPreferences();
            InitializeWindowSize();
            await CheckRestart();
        }
        await CheckOpening();
#if CATALOG_BENCHMARK
        await BenchmarkCatalog();
#endif
    }

    private async Task<bool> Run(Func<Task<Result>> operation, bool loading = false, bool adding = false,
        Guid? selectId = null, bool selectActive = false)
    {
        if (busy) return false;
        busy = true;
        Root.IsHitTestVisible = false;
        try
        {
            var id = SelectedProfile?.Id;
            var result = await operation();
            if (result == Result.Unreadable)
            {
                BringForward();
                if (await Confirm(T("Recovery"), T("RecoveryBody"), T("Restore")))
                    result = await service.RestoreAsync();
                loading = true;
            }
            if (result == Result.Success)
            {
                ImportButton.IsEnabled = AddButton.IsEnabled = Search.IsEnabled = Profiles.IsEnabled = true;
                Retry.Visibility = Visibility.Collapsed;
                session.Refresh();
                if (selectActive && AppWindow.IsVisible && !minimized) selectId = RegistryProfileId();
                if ((adding || selectId.HasValue) && Search.Text.Length != 0) Search.Text = "";
                Refresh(adding ? service.Profiles.LastOrDefault()?.Id : selectId ?? id);
                return true;
            }
            string message = T(result switch
            {
                Result.Conflict or Result.Missing => "Conflict",
                Result.Invalid => "Invalid",
                Result.DuplicateCard => "DuplicateCard",
                Result.Unreadable => "Recovery",
                _ => "StorageError"
            });
            if (loading || result is Result.Conflict or Result.Missing)
            {
                BringForward();
                ImportButton.IsEnabled = AddButton.IsEnabled = Search.IsEnabled = Profiles.IsEnabled = false;
                catalog.Clear();
                Details.Visibility = Visibility.Collapsed;
                EmptyPanel.Visibility = Retry.Visibility = Visibility.Visible;
                EmptyTitle.Text = T("Error");
                Hint.Text = "";
            }
            if (result != Result.Unreadable) await Notice(T("Error"), message);
            return false;
        }
        finally
        {
            Root.IsHitTestVisible = true;
            busy = false;
        }
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!busy && Root.IsLoaded && Search.IsEnabled) Refresh(SelectedProfile?.Id);
    }

    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (!refreshingProfiles) ShowDetails(animate: true);
    }

    private void ShowDetails(bool animate)
    {
        var row = Profiles.SelectedItem as ProfileRow;
        EmptyPanel.Visibility = row is null ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = row is null ? Visibility.Collapsed : Visibility.Visible;
        if (row is null)
        {
            bool empty = service.Profiles.Count == 0;
            EmptyTitle.Text = T(empty ? "Empty" : "NoMatch");
            Hint.Text = T(empty ? "Intro" : "TryAgain");
            return;
        }
        var item = row.Value;
        Favorite.Foreground = row.Marker;
        Alias.Text = item.Name;
        AutoLogin.IsChecked = item.Card.Reusable;
        SwitchButton.Content = T("ApplyRoot");
        if (animate) AnimateDetails();
        Favorite.Content = item.Favorite ? "★" : "☆";
        ModifiedDate.Text = $"{T("Modified")}   {item.Modified.ToLocalTime():dd.MM.yyyy HH:mm}";
        Note.Text = item.Note.Length == 0 ? T("NoNote") : item.Note;
    }

    private async void AutoLoginClick(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } profile) return;
        var enabled = AutoLogin.IsChecked == true;
        if (!busy && !dialogOpen && enabled != profile.Card.Reusable)
        {
            bool writeFailed = false;
            await Run(async () =>
            {
                var result = await service.SaveCardAsync(profile, profile.EbxoRoot, profile.Card with { Reusable = enabled });
                if (result == Result.Success) writeFailed = !ebxo.TryWriteAutoLogin(enabled);
                return result;
            });
            if (writeFailed) await Notice(T("AutoLogin"), T("AutoLoginWriteError"));
        }
        AutoLogin.IsChecked = SelectedProfile?.Card.Reusable == true;
    }

    private async void Toggle(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is { } item) await Run(() => service.ToggleFavoriteAsync(item.Id));
    }

    private async void Delete(object sender, RoutedEventArgs e)
    {
        if (busy || SelectedProfile is not { } item) return;
        if (await Confirm(T("DeleteTitle"), item.Name + "\n\n" + T("Confirm"), T("Delete")))
            await Run(() => service.DeleteAsync(item.Id));
    }

    private async void Add(object sender, RoutedEventArgs e) => await Editor(null);
    private async void Edit(object sender, RoutedEventArgs e) => await Editor(SelectedProfile);
    private async void UseRow(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ProfileRow row })
        {
            Profiles.SelectedItem = row;
            await ApplyProfile(row.Value);
        }
    }

    private async void ListKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && SelectedProfile is { } item)
        {
            e.Handled = true;
            await ApplyProfile(item);
        }
    }

    private async Task Editor(Profile? item, bool automatic = false)
    {
        if (busy || dialogOpen) return;
        (string Root, EbxoCard Card)? source = item != null
            ? (item.EbxoRoot, item.Card)
            : automatic ? session.Snapshot : ebxo.ReadSettings();
        if (source is not { } settings)
        {
            if (!automatic) await Notice(T("Error"), T("RegistryReadError"));
            return;
        }
        if (item == null)
        {
            var (match, target, card) = service.MatchRegistryCard(settings.Card);
            if (match == RegistryMatch.Duplicate)
            {
                if (!automatic) await Notice(T("Add"), string.Format(T("ProfileExists"), target!.Name));
                return;
            }
            if (automatic && preferences.IsIgnored(settings.Card.Id)) return;
            if (target == null && automatic && !await Offer(settings.Card)) return;
            if (target != null)
            {
                var message = T(match switch
                {
                    RegistryMatch.ByName => automatic ? "ChangedProfileBody" : "UpdateByName",
                    RegistryMatch.ById => "UpdateById",
                    RegistryMatch.Split => "UpdateSplit",
                    _ => throw new InvalidOperationException()
                });
                var body = string.Format(message, target.Name, settings.Card.Name);
                bool confirmed = automatic
                    ? await Offer(card, body)
                    : await Confirm(T("UpdateProfile"), body, T("Update"));
                if (confirmed && await RegistryUnchanged(settings))
                {
                    if (await Run(() => service.SaveCardAsync(target, settings.Root, card), selectId: target.Id))
                        await SetIgnored(card.Id, false);
                }
                return;
            }
        }
        var editor = new ProfileEditorViewModel(service, item, settings.Root, settings.Card);
        var name = new TextBox { Header = T("Name"), MaxLength = 80, Text = editor.Name, IsReadOnly = editor.IsNew };
        AutomationProperties.SetAutomationId(name, "CardName");
        var autoLogin = new CheckBox { Content = T("AutoLogin"), IsChecked = editor.Reusable };
        var note = new TextBox { Header = T("Note"), MaxLength = 1000, Text = editor.Note,
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 112 };
        var color = new ComboBox { Header = T("Color"), HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = FrameBorder.Resources["ColorOptionTemplate"].As<DataTemplate>() };
        foreach (var value in Enum.GetValues<ProfileColor>())
            color.Items.Add(new ProfileColorOption(value, T(value.ToString())));
        color.SelectedIndex = (int)editor.Color;
        var fields = new StackPanel { Spacing = 10, Children = { name, color, note } };
        if (item == null) fields.Children.Insert(1, autoLogin);
        var form = FormHost(T(item is null ? "Add" : "Edit"));
        if (await ShowForm(form, fields, null, name, compactWidth: 260) != FormResult.Primary) return;
        if (item == null && !await RegistryUnchanged(settings)) return;
        editor.Name = name.Text;
        editor.Note = note.Text;
        editor.Color = (ProfileColor)color.SelectedIndex;
        editor.Reusable = autoLogin.IsChecked == true;
        if (!editor.HasChanges) return;
        bool saved = await Run(editor.SaveAsync, adding: editor.IsNew);
        if (saved && editor.IsNew)
            await SetIgnored(settings.Card.Id, false);
    }
}

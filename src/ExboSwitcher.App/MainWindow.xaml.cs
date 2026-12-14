using ExboSwitcher.Core;
using ExboSwitcher.Infrastructure;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.ApplicationModel.Resources;
using Windows.System;

namespace ExboSwitcher.App;

public sealed class ProfileRow(Profile profile)
{
    public Profile Value => profile;
    public string Name => profile.Name;
    public string Star => profile.Favorite ? "★ " : "";
    public SolidColorBrush Marker => new(profile.Color switch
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
    private Profile? Active => (Profiles.SelectedItem as ProfileRow)?.Value;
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
        IRegFileImporter importer, LauncherRestart restart, IRecoveryStore journal,
        StartupRegistration startup)
    {
        this.restart = restart;
        this.journal = journal;
        this.startup = startup;
        this.importer = importer;
        this.launcher = launcher;
        this.preferencesStore = preferencesStore;
        this.service = service;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonForegroundColor = Microsoft.UI.Colors.White;
        AutoLogin.Content = T("AutoLogin");
        SwitchButton.Content = T("ApplyRoot");
        ManualButton.Content = T("ManualShort");
        RestartButton.Content = T("Restart");
        ImportButton.Content = T("Import");
        NoteLabel.Text = T("Note");
        Status.Text = T("Local");
        Retry.Content = T("Retry");
        AutomationProperties.SetName(Favorite, T("Favorite"));
        AutomationProperties.SetName(AddButton, AddText);
        AutomationProperties.SetName(Profiles, T("Profiles"));
        AddButton.IsEnabled = false;
        CenterOnStartup();
        SetupDesktop();
        AutomationProperties.SetName(MoreButton, T("More"));
        ToolTipService.SetToolTip(MoreButton, T("More"));
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated)
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
                {
                    if (!exiting && Root.IsLoaded && initialized && !busy && !dialogOpen && AddButton.IsEnabled)
                        await Run(service.LoadAsync, loading: true);
                });
        };
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint window);

    private void CenterOnStartup()
    {
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
        var area = display.WorkArea;
        var bounds = display.OuterBounds;
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        int width = Math.Min(area.Width, (int)(860 * scale));
        int height = Math.Min(area.Height, (int)(540 * scale));
        AppWindow.MoveAndResize(new(
            bounds.X + area.X + (area.Width - width) / 2,
            bounds.Y + area.Y + (area.Height - height) / 2,
            width, height));
    }

    private void UpdateMinimumSize()
    {
        double scale = Root.XamlRoot.RasterizationScale;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(720 * scale);
            presenter.PreferredMinimumHeight = (int)(440 * scale);
        }
    }

    private async void LoadedWindow(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, Root))
        {
            UpdateMinimumSize();
            Root.XamlRoot.Changed += (_, _) => UpdateMinimumSize();
            await LoadPreferences();
            await CheckRestart();
        }
        await Run(service.LoadAsync, loading: true);
    }

    private async Task Run(Func<Task<Result>> operation, bool loading = false, bool adding = false,
        Guid? selectId = null)
    {
        if (busy) return;
        busy = true;
        Root.IsHitTestVisible = false;
        try
        {
            var id = Active?.Id;
            var result = await operation();
            if (result == Result.Unreadable)
            {
                BringForward();
                var dialog = Dialog(T("Recovery"), T("RecoveryBody"), T("Restore"));
                if (await ShowDialog(dialog) == ContentDialogResult.Primary)
                    result = await service.RestoreAsync();
                loading = true;
            }
            if (result == Result.Success)
            {
                ImportButton.IsEnabled = AddButton.IsEnabled = Search.IsEnabled = Profiles.IsEnabled = true;
                Retry.Visibility = Visibility.Collapsed;
                if (adding || selectId.HasValue) Search.Text = "";
                Refresh(adding ? service.Profiles.LastOrDefault()?.Id : selectId ?? id);
                return;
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
                Profiles.ItemsSource = null;
                Details.Visibility = Visibility.Collapsed;
                EmptyPanel.Visibility = Retry.Visibility = Visibility.Visible;
                EmptyTitle.Text = T("Error");
                Hint.Text = message;
            }
            else await new ContentDialog { XamlRoot = Root.XamlRoot, Title = T("Error"),
                Content = message, CloseButtonText = T("Close") }.ShowAsync();
        }
        finally
        {
            Root.IsHitTestVisible = true;
            busy = false;
        }
    }

    private void Refresh(Guid? id)
    {
        var rows = service.Search(Search.Text, preferences.FavoritesFirst)
            .Select(p => new ProfileRow(p)).ToArray();
        Profiles.ItemsSource = rows;
        Profiles.SelectedItem = rows.FirstOrDefault(r => r.Value.Id == id) ?? rows.FirstOrDefault();
        if (Profiles.SelectedItem is not null) Profiles.ScrollIntoView(Profiles.SelectedItem);
        ShowDetails();
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!busy && Root.IsLoaded && Search.IsEnabled) Refresh(Active?.Id);
    }

    private void Selected(object sender, SelectionChangedEventArgs e) => ShowDetails();

    private void ShowDetails()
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
        AnimateDetails();
        Favorite.Content = item.Favorite ? "★" : "☆";
        ModifiedDate.Text = $"{T("Modified")}   {item.Modified.ToLocalTime():dd.MM.yyyy HH:mm}";
        Note.Text = item.Note.Length == 0 ? T("NoNote") : item.Note;
    }

    private ContentDialog Dialog(string title, object content, string action) => new()
    {
        XamlRoot = Root.XamlRoot, Title = title, Content = content,
        PrimaryButtonText = action, CloseButtonText = T("Cancel"),
        DefaultButton = ContentDialogButton.Close
    };

    private async void AutoLoginClick(object sender, RoutedEventArgs e)
    {
        if (Active is not { } profile) return;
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
        AutoLogin.IsChecked = Active?.Card.Reusable == true;
    }

    private async void Toggle(object sender, RoutedEventArgs e)
    {
        if (Active is { } item) await Run(() => service.ToggleFavoriteAsync(item.Id));
    }

    private async void Delete(object sender, RoutedEventArgs e)
    {
        if (busy || Active is not { } item) return;
        var dialog = Dialog(T("DeleteTitle"), item.Name + "\n\n" + T("Confirm"), T("Delete"));
        if (await ShowDialog(dialog) == ContentDialogResult.Primary)
            await Run(() => service.DeleteAsync(item.Id));
    }

    private async void Add(object sender, RoutedEventArgs e) => await Editor(null);
    private async void Edit(object sender, RoutedEventArgs e) => await Editor(Active);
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
        if (e.Key == VirtualKey.Enter && Active is { } item)
        {
            e.Handled = true;
            await ApplyProfile(item);
        }
    }

    private async Task Editor(Profile? item)
    {
        if (busy || dialogOpen) return;
        (string Root, EbxoCard Card)? source = item == null ? ebxo.ReadSettings() : (item.EbxoRoot, item.Card);
        if (source is not { } settings)
        {
            await Notice(T("Error"), T("RegistryReadError"));
            return;
        }
        if (item == null)
        {
            var (match, target, card) = service.MatchRegistryCard(settings.Card);
            if (match == RegistryMatch.Duplicate)
            {
                await Notice(T("Add"), T("ProfileExists"));
                return;
            }
            if (target != null)
            {
                var message = T(match switch
                {
                    RegistryMatch.ByName => "UpdateByName",
                    RegistryMatch.ById => "UpdateById",
                    RegistryMatch.Split => "UpdateSplit",
                    _ => throw new InvalidOperationException()
                });
                var prompt = Dialog(T("UpdateProfile"), string.Format(message, target.Name, settings.Card.Name), T("Update"));
                if (await ShowDialog(prompt) == ContentDialogResult.Primary)
                    await Run(() => service.SaveCardAsync(target, settings.Root, card), selectId: target.Id);
                return;
            }
        }
        var name = new TextBox { Header = T("Name"), MaxLength = 80, Text = settings.Card.Name, IsReadOnly = item == null };
        AutomationProperties.SetAutomationId(name, "CardName");
        var autoLogin = new CheckBox { Content = T("AutoLogin"), IsChecked = settings.Card.Reusable };
        var note = new TextBox { Header = T("Note"), MaxLength = 1000, Text = item?.Note ?? "",
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 112 };
        var color = new ComboBox { Header = T("Color"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var value in Enum.GetValues<ProfileColor>()) color.Items.Add(T(value.ToString()));
        color.SelectedIndex = (int)(item?.Color ?? ProfileColor.Blue);
        var fields = new StackPanel { Spacing = 10, Children = { name, color, note } };
        if (item == null) fields.Children.Insert(1, autoLogin);
        var dialog = Dialog(T(item is null ? "Add" : "Edit"), new ScrollViewer { Content = fields,
            MaxHeight = Math.Max(160, Root.ActualHeight - 208) }, T("Save"));
        void Validate() => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        name.TextChanged += (_, _) => Validate();
        Validate();
        if (await ShowDialog(dialog) != ContentDialogResult.Primary) return;
        var selected = (ProfileColor)color.SelectedIndex;
        await Run(() => item is null ? service.AddAsync(settings.Root,
            settings.Card with { Reusable = autoLogin.IsChecked == true }, note.Text, selected)
            : service.EditAsync(item.Id, name.Text, note.Text, selected), adding: item is null);
    }
}

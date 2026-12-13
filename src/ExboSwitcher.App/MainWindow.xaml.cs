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
    public string Star => profile.Favorite ? "★" : "";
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
            Progress.IsIndeterminate = value && preferences.Animations && systemSettings.AnimationsEnabled;
            Details.IsHitTestVisible = !value;
            CaptureButton.IsEnabled = MoreButton.IsEnabled = !value;
        }
    }
    private Profile? Active => (Profiles.SelectedItem as ProfileRow)?.Value;
    private string T(string key) => resources.GetString(key);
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
        switcher = new(service, launcher);
        sessions = new SessionOperations(service, switcher, restart);
        Sessions = new(() => Active, CaptureLogin, profile => UseProfile(profile, true));
        this.launcher = launcher;
        this.preferencesStore = preferencesStore;
        this.service = service;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonForegroundColor = Microsoft.UI.Colors.White;
        EditButton.Content = T("Edit");
        SwitchButton.Content = T("SignIn");
        CaptureButton.Content = T("SaveSession");
        RefreshButton.Content = T("RefreshSession");
        ManualButton.Content = T("ManualShort");
        RestartButton.Content = T("Restart");
        RevealButton.Content = T("Reveal");
        ImportButton.Content = T("Import");
        DeleteButton.Content = T("Delete");
        NoteLabel.Text = T("Note");
        Status.Text = T("Local");
        Retry.Content = T("Retry");
        AutomationProperties.SetName(Favorite, T("Favorite"));
        AutomationProperties.SetName(AddButton, AddText);
        AutomationProperties.SetName(Profiles, T("Profiles"));
        AddButton.IsEnabled = false;
        SetupDesktop();
        AutomationProperties.SetName(MoreButton, T("More"));
        ToolTipService.SetToolTip(MoreButton, T("More"));
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated &&
                preferences.MaskLogin && Active is { } item) RenderLogin(item, false);
            if (args.WindowActivationState != WindowActivationState.Deactivated)
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
                {
                    if (!exiting && Root.IsLoaded && initialized && !busy && !dialogOpen && AddButton.IsEnabled)
                        await Run(service.LoadAsync, loading: true);
                });
        };
    }

    private void Resize(bool initial)
    {
        double scale = Root.XamlRoot.RasterizationScale;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(720 * scale);
            presenter.PreferredMinimumHeight = (int)(440 * scale);
        }
        if (initial) AppWindow.Resize(new((int)(860 * scale), (int)(540 * scale)));
    }

    private async void LoadedWindow(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, Root))
        {
            Resize(true);
            Root.XamlRoot.Changed += (_, _) => Resize(false);
            await LoadPreferences();
            await CheckRestart();
        }
        await Run(service.LoadAsync, loading: true);
    }

    private async Task Run(Func<Task<Result>> operation, bool loading = false, bool adding = false)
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
                if (adding) Search.Text = "";
                Refresh(adding ? service.Profiles.LastOrDefault()?.Id : id);
                if (adding && !loading) Notify("ProfileSaved");
                return;
            }
            string message = T(result switch
            {
                Result.Conflict or Result.Missing => "Conflict",
                Result.Invalid => "Invalid",
                Result.LoginMismatch => "LoginMismatch",
                Result.DuplicateLogin => "DuplicateLogin",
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
        var rows = service.Search(Search.Text, preferences.FavoritesFirst, preferences.RecentFirst)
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
        var item = Active;
        EmptyPanel.Visibility = item is null ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (item is null)
        {
            bool empty = service.Profiles.Count == 0;
            EmptyTitle.Text = T(empty ? "Empty" : "NoMatch");
            Hint.Text = T(empty ? "Intro" : "TryAgain");
            return;
        }
        Alias.Text = item.Name;
        RenderLogin(item, !preferences.MaskLogin);
        AnimateDetails();
        Favorite.Content = item.Favorite ? "★" : "☆";
        Dates.Text = $"{T("Created")}   {item.Created.ToLocalTime():dd.MM.yyyy HH:mm}\n" +
            $"{T("Modified")}   {item.Modified.ToLocalTime():dd.MM.yyyy HH:mm}";
        if (item.LoginConfirmedAt is { } confirmed)
            Dates.Text += $"\n{T("LoginConfirmedAt")}   {confirmed.ToLocalTime():dd.MM.yyyy HH:mm}";
        if (item.LastUsed is { } used)
            Dates.Text += $"\n{T("LastUsed")}   {used.ToLocalTime():dd.MM.yyyy HH:mm}";
        Note.Text = item.Note.Length == 0 ? T("NoNote") : item.Note;
    }

    private ContentDialog Dialog(string title, object content, string action) => new()
    {
        XamlRoot = Root.XamlRoot, Title = title, Content = content,
        PrimaryButtonText = action, CloseButtonText = T("Cancel"),
        DefaultButton = ContentDialogButton.Close
    };

    private async void Toggle(object sender, RoutedEventArgs e)
    {
        if (Active is { } item) await Run(() => service.ToggleFavoriteAsync(item.Id));
    }

    private async void Delete(object sender, RoutedEventArgs e)
    {
        if (busy || Active is not { } item) return;
        var dialog = Dialog(T("DeleteTitle"), item.Name + "\n\n" + T("Confirm"), T("Delete"));
        if (!preferences.ConfirmDeletion || await ShowDialog(dialog) == ContentDialogResult.Primary)
            await Run(() => service.DeleteAsync(item.Id));
    }

    private async void Add(object sender, RoutedEventArgs e) => await Editor(null);
    private async void Edit(object sender, RoutedEventArgs e) => await Editor(Active);
    private async void UseRow(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ProfileRow row })
        {
            Profiles.SelectedItem = row;
            await Sessions.SignInCommand.ExecuteAsync(null);
        }
    }

    private async void ListKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && Active is { } item)
        {
            e.Handled = true;
            await Sessions.SignInCommand.ExecuteAsync(null);
        }
    }

    private async Task Editor(Profile? item, string? confirmedLogin = null)
    {
        if (busy) return;
        var name = new TextBox { Header = T("Name"), MaxLength = 80, Text = item?.Name ?? "" };
        var note = new TextBox { Header = T("Note"), MaxLength = 1000, Text = item?.Note ?? "",
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 112 };
        var color = new ComboBox { Header = T("Color"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var value in Enum.GetValues<ProfileColor>()) color.Items.Add(T(value.ToString()));
        color.SelectedIndex = (int)(item?.Color ?? ProfileColor.Blue);
        var login = new TextBox { Header = T("LoginOptional"), MaxLength = 254, Text = item?.Login ?? "" };
        var fields = new StackPanel { Spacing = 10, Children = { name, login, color, note } };
        if (confirmedLogin != null)
        {
            login.Visibility = Visibility.Collapsed;
            name.Text = $"{T("SuggestedName")} {service.Profiles.Count + 1}";
        }
        var dialog = Dialog(T(confirmedLogin != null ? "SaveSession" : item is null ? "Add" : "Edit"), new ScrollViewer { Content = fields,
            MaxHeight = Math.Max(160, Root.ActualHeight - 208) }, T("Save"));
        dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        if (await ShowDialog(dialog) != ContentDialogResult.Primary) return;
        var selected = (ProfileColor)color.SelectedIndex;
        if (confirmedLogin != null)
        {
            await Run(() => sessions.CaptureAsync(new(confirmedLogin, name.Text, note.Text, selected)), adding: true);
            return;
        }
        await Run(() => item is null ? service.AddAsync(name.Text, note.Text, selected, login.Text)
            : service.EditAsync(item.Id, name.Text, note.Text, selected, login.Text), adding: item is null);
    }
}

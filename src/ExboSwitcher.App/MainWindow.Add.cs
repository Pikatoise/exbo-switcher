using ExboSwitcher.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private async Task ShowAddProfile(string[]? dropped = null)
    {
        if (!CanImport) return;
        var form = FormHost(T("Add"));
        var registryTab = new SelectorBarItem { Text = T("RegistryTab") };
        var importTab = new SelectorBarItem { Text = T("ImportTab") };
        AutomationProperties.SetAutomationId(registryTab, "RegistryTab");
        AutomationProperties.SetAutomationId(importTab, "ImportTab");
        var tabs = new SelectorBar { Items = { registryTab, importTab },
            SelectedItem = dropped == null ? registryTab : importTab };
        var registry = new StackPanel { Spacing = 10 };
        Func<Task<bool>>? saveRegistry = null;
        string registryAction = "";
        bool importing = dropped != null;
        var files = new ImportPanel(this, form);
        files.Changed += FilesChanged;
        var header = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 0, 12),
            Children = { tabs, files.Toolbar } };
        var body = new Grid { Children = { registry, files.Content } };

        void ReadRegistry()
        {
            registry.Children.Clear();
            registryAction = T("AddAction");
            saveRegistry = null;
            if (ebxo.ReadSettings() is not { } settings)
            {
                registry.Children.Add(Wrapped(T("RegistryReadError")));
                return;
            }
            var (match, target, card) = service.MatchRegistryCard(settings.Card);
            if (target == null)
            {
                var editor = new ProfileEditorViewModel(service, null, settings.Root, card);
                var (fields, _, read) = EditorFields(editor);
                registry.Children.Add(fields);
                saveRegistry = async () =>
                {
                    read();
                    return await CheckSnapshot() && await SaveEditor(editor, card.Id);
                };
                return;
            }

            registry.Children.Add(new TextBox { Header = T("Name"), Text = settings.Card.Name, IsReadOnly = true });
            registry.Children.Add(SettingHint(T(settings.Card.Reusable ? "ImportAutoLoginOn" : "ImportAutoLoginOff")));
            if (match == RegistryMatch.Duplicate)
            {
                registry.Children.Add(Wrapped(string.Format(T("ProfileExists"), target.Name)));
                return;
            }
            var message = string.Format(T(UpdateMessageKey(match, false)), target.Name, settings.Card.Name);
            registry.Children.Add(Wrapped(message));
            registryAction = T("Update");
            saveRegistry = async () => await Confirm(T("UpdateProfile"), message, T("Update")) &&
                await CheckSnapshot() && await UpdateRegistryProfile(target, settings.Root, card);

            async Task<bool> CheckSnapshot()
            {
                if (await RegistryUnchanged(settings)) return true;
                ReadRegistry();
                form.Primary.Content = registryAction;
                return false;
            }
        }

        bool CanSubmit() => AddButton.IsEnabled &&
            (importing ? !files.Checking && files.Selected.Length > 0 : saveRegistry != null);

        void FilesChanged()
        {
            if (importing) form.Primary.IsEnabled = CanSubmit();
        }

        void SwitchTab()
        {
            importing = tabs.SelectedItem == importTab;
            registry.Visibility = importing ? Visibility.Collapsed : Visibility.Visible;
            files.Toolbar.Visibility = files.Content.Visibility = importing ? Visibility.Visible : Visibility.Collapsed;
            form.Scroll.ChangeView(null, 0, null, true);
            form.Primary.Content = importing ? T("ImportAction") : registryAction;
            form.Primary.IsEnabled = CanSubmit();
        }

        async Task<bool> Submit()
        {
            if (!importing) return saveRegistry != null && await saveRegistry();
            var cards = files.Selected;
            return await Run(() => service.ImportCardsAsync(cards), adding: true);
        }

        ReadRegistry();
        tabs.SelectionChanged += (_, _) => SwitchTab();
        if (dropped != null)
        {
            body.Loaded += LoadDrop;
            async void LoadDrop(object sender, RoutedEventArgs args)
            {
                body.Loaded -= LoadDrop;
                await files.Append(dropped);
            }
        }
        try
        {
            await ShowForm(form, body, 540, splitButtons: true, header: header,
                configure: (_, _) => SwitchTab(), canSubmit: CanSubmit, submit: Submit);
        }
        finally
        {
            files.Changed -= FilesChanged;
            files.Close();
        }
    }

    private static TextBlock Wrapped(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}

using ExboSwitcher.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private sealed class ImportPanel
    {
        private readonly MainWindow owner;
        private readonly FormWindow form;
        public event Action? Changed;
        private readonly ImportQueue queue = new();
        private readonly Button pick = new();
        private readonly Button clear = new() { HorizontalAlignment = HorizontalAlignment.Right };
        private readonly TextBlock summary = Wrapped("");
        private readonly TextBlock notice = Wrapped("");
        private readonly StackPanel list = new() { Spacing = 10 };
        private readonly Dictionary<ImportQueue.Entry, Action> refresh = [];
        private bool closed;

        public StackPanel Toolbar { get; }
        public StackPanel Content { get; }
        public bool Checking { get; private set; }
        public ImportCard[] Selected { get; private set; } = [];

        public ImportPanel(MainWindow owner, FormWindow form)
        {
            this.owner = owner;
            this.form = form;
            pick.Content = owner.T("PickFiles");
            clear.Content = owner.T("ClearFiles");
            AutomationProperties.SetAutomationId(pick, "PickFiles");
            AutomationProperties.SetAutomationId(clear, "ClearFiles");
            AutomationProperties.SetAutomationId(summary, "ImportSummary");
            pick.Click += async (_, _) => await Append();
            clear.Click += (_, _) =>
            {
                queue.Clear();
                refresh.Clear();
                list.Children.Clear();
                notice.Visibility = Visibility.Collapsed;
                Validate();
            };
            Toolbar = new StackPanel { Spacing = 6, Children = { new Grid { Children = { pick, clear } }, summary } };
            notice.Visibility = Visibility.Collapsed;
            Content = new StackPanel { Spacing = 8, Children = { notice, list } };
            clear.IsEnabled = false;
            summary.Text = owner.T("ImportHint");
        }

        public void Close() => closed = true;

        public async Task Append(string[]? dropped = null)
        {
            if (closed || Checking) return;
            Checking = true;
            pick.IsEnabled = clear.IsEnabled = false;
            list.IsHitTestVisible = false;
            notice.Visibility = Visibility.Collapsed;
            Changed?.Invoke();
            try
            {
                if (dropped == null)
                {
                    var picker = new FileOpenPicker(form.AppWindow.Id);
                    foreach (var extension in ImportExtensions) picker.FileTypeFilter.Add(extension);
                    var files = await picker.PickMultipleFilesAsync();
                    if (closed || files == null) return;
                    dropped = files.Select(file => file.Path).ToArray();
                }
                var paths = queue.NewPaths(dropped).ToArray();
                for (int i = 0; i < paths.Length; i++)
                {
                    summary.Text = $"{owner.T("Checking")} {i + 1}/{paths.Length}";
                    var inspection = await owner.importer.InspectAsync(paths[i]);
                    if (closed) return;
                    AddRow(queue.Add(paths[i], inspection));
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (SetupError(e) || e is NotSupportedException)
            {
                if (closed) return;
                notice.Text = owner.T(dropped == null ? "ImportPickerError" : "ImportPreviewError");
                notice.Visibility = Visibility.Visible;
            }
            finally
            {
                Checking = false;
                if (!closed)
                {
                    pick.IsEnabled = list.IsHitTestVisible = true;
                    Validate();
                }
            }
        }

        private void Validate()
        {
            Selected = queue.Validate(owner.service.Profiles);
            foreach (var update in refresh.Values) update();
            int count = queue.Entries.Count;
            clear.IsEnabled = !Checking && count > 0;
            summary.Text = count == 0 ? owner.T("ImportHint") : $"{owner.T("Selected")} {Selected.Length} / {count}";
            Changed?.Invoke();
        }

        private void AddRow(ImportQueue.Entry entry)
        {
            string file = Path.GetFileName(entry.Path);
            var check = new CheckBox { Content = Wrapped(file), HorizontalAlignment = HorizontalAlignment.Stretch };
            var remove = new Button { Content = new FontIcon { Glyph = "\uE711", FontSize = 12 }, Width = 32, Height = 32 };
            AutomationProperties.SetAutomationId(check, "ImportCheck");
            AutomationProperties.SetAutomationId(remove, "RemoveFile");
            AutomationProperties.SetName(remove, string.Format(owner.T("RemoveFile"), file));
            Grid.SetColumn(remove, 1);
            var heading = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = GridLength.Auto } },
                Children = { check, remove }
            };
            var error = Wrapped("");
            error.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 178, 157));
            var row = new StackPanel { Spacing = 6, Padding = new Thickness(12),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 40, 40, 45)),
                Children = { heading, error } };
            var fields = new StackPanel { Spacing = 6 };
            if (entry.Card is { } card)
            {
                var name = new TextBox { Text = entry.Name, MaxLength = 80, PlaceholderText = owner.T("Name") };
                var root = new TextBox { Text = entry.Root, Header = owner.T("ImportRoot"), MaxLength = 1024 };
                AutomationProperties.SetAutomationId(name, "ImportName");
                AutomationProperties.SetAutomationId(root, "ImportRoot");
                fields.Children.Add(SettingHint(owner.T(card.Reusable ? "ImportAutoLoginOn" : "ImportAutoLoginOff")));
                fields.Children.Add(name);
                fields.Children.Add(root);
                row.Children.Add(fields);
                name.TextChanged += (_, _) => { entry.Name = name.Text; Validate(); };
                root.TextChanged += (_, _) => { entry.Root = root.Text; Validate(); };
            }
            check.Click += (_, _) => { entry.Checked = check.IsChecked == true; Validate(); };
            remove.Click += (_, _) =>
            {
                queue.Remove(entry);
                refresh.Remove(entry);
                list.Children.Remove(row);
                Validate();
            };
            refresh.Add(entry, () =>
            {
                check.IsEnabled = entry.ErrorKey == null;
                check.IsChecked = entry.Checked;
                fields.Visibility = entry.ErrorKey == "DuplicateCard" ? Visibility.Collapsed : Visibility.Visible;
                error.Visibility = entry.ErrorKey == null ? Visibility.Collapsed : Visibility.Visible;
                if (entry.ErrorKey is { } key)
                {
                    error.Text = owner.T(key);
                    AutomationProperties.SetAutomationId(error, key);
                }
            });
            list.Children.Add(row);
        }
    }
}

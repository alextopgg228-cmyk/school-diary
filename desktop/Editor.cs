using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SchoolDiary.Desktop
{
    internal sealed class Choice
    {
        public object Id { get; }
        public string Name { get; }
        public Choice(object id, string name) { Id = id; Name = name; }
    }

    internal sealed class Editor : Window
    {
        private readonly StackPanel form = new StackPanel();
        private readonly Dictionary<string, Func<object>> readers = new Dictionary<string, Func<object>>();

        public Editor(Window owner, string title, string context = null)
        {
            Owner = owner;
            Title = title;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 14;
            Background = Brushes.White;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            MinWidth = 390;
            Width = 440;
            MaxHeight = Math.Max(410,SystemParameters.WorkArea.Height-35);
            SizeToContent = SizeToContent.Height;
            var layout = new DockPanel { Margin = new Thickness(18) };
            if (!string.IsNullOrWhiteSpace(context))
            {
                var heading = new TextBlock { Text = context, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,9) };
                DockPanel.SetDock(heading, Dock.Top);
                layout.Children.Add(heading);
            }
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,14,0,0) };
            var save = new Button { Content = "Сохранить", IsDefault = true, Style = (Style)Application.Current.FindResource("Primary") };
            var cancel = new Button { Content = "Отмена", IsCancel = true };
            save.Click += (sender, args) => DialogResult = true;
            actions.Children.Add(save);
            actions.Children.Add(cancel);
            DockPanel.SetDock(actions, Dock.Bottom);
            layout.Children.Add(actions);
            layout.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = layout;
        }

        private void Add(string key, string label, Control control, Func<object> read)
        {
            form.Children.Add(new Label { Content = label, Target = control, Padding = new Thickness(0,7,0,3) });
            form.Children.Add(control);
            readers[key] = read;
        }

        public void Text(string key, string label, string value = "", int limit = 500)
        {
            var box = new TextBox { Text = value, MaxLength = limit };
            Add(key,label,box,()=>box.Text);
        }

        public void Password(string key, string label)
        {
            var box = new PasswordBox { MaxLength = 128 };
            Add(key,label,box,()=>box.Password);
        }

        public void Bool(string key, string label, bool value)
        {
            var box = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0,9,0,0) };
            form.Children.Add(box);
            readers[key] = () => box.IsChecked == true;
        }

        public void Day(string key, string label, string value)
        {
            var box = new DatePicker();
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) box.SelectedDate = parsed;
            Add(key,label,box,()=>box.SelectedDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
        }

        public void Drop(string key, string label, List<Choice> choices, object value = null)
        {
            var box = new ComboBox { ItemsSource = choices, SelectedValue = value, Margin = new Thickness(0) };
            if (box.SelectedIndex < 0 && choices.Count > 0) box.SelectedIndex = 0;
            Add(key,label,box,()=>box.SelectedValue);
        }

        public Dictionary<string,object> Values()
        {
            var result = new Dictionary<string,object>();
            foreach (var pair in readers) result[pair.Key] = pair.Value();
            return result;
        }
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Anemos.UI
{
    /// <summary>A question with two answers, in the colors of the window. Closing it is no answer.</summary>
    internal sealed class QuestionWindow : Window
    {
        /// <summary>True for the second button, which stands out.</summary>
        public event Action<bool> Answered;

        public QuestionWindow(string title, string text, string first, string second)
        {
            Dress(this);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            buttons.Children.Add(Choice(first, Palette.Raised, Palette.Text, () => Answer(false)));
            buttons.Children.Add(Choice(second, Palette.Daily, Palette.OnAccent, () => Answer(true)));
            var content = new StackPanel { Width = 520 };
            content.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
            content.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(buttons);
            Content = new Border { Padding = new Thickness(28, 22, 28, 22), Child = content };
        }

        private void Answer(bool second)
        {
            Close();
            Answered?.Invoke(second);
        }

        /// <summary>The look that the questions of Anemos share.</summary>
        internal static void Dress(Window window)
        {
            window.Title = "Anemos";
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.ResizeMode = ResizeMode.NoResize;
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.Topmost = true;
            window.Background = new SolidColorBrush(Palette.Back);
            window.Foreground = new SolidColorBrush(Palette.Text);
            window.FontFamily = new FontFamily("Segoe UI");
            window.FontSize = 16;
        }

        internal static Button Choice(string text, Color back, Color front, Action click)
        {
            var box = new FrameworkElementFactory(typeof(Border));
            box.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            box.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            box.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var button = new Button
            {
                Content = text, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(10, 0, 0, 0), FontWeight = FontWeights.SemiBold,
                Background = new SolidColorBrush(back), Foreground = new SolidColorBrush(front), Template = new ControlTemplate(typeof(Button)) { VisualTree = box }
            };
            button.Click += (sender, e) => click();
            return button;
        }
    }
}

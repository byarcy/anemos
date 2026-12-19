using System.Windows;

namespace Anemos.UI
{
    /// <summary>The icon of a tab, a button or a card title. It is a character of the icon font of Windows, or the name of a drawing in IconSet.</summary>
    public static class Glyph
    {
        public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Glyph), new PropertyMetadata(""));

        public static string GetIcon(DependencyObject item) => (string)item.GetValue(IconProperty);
        public static void SetIcon(DependencyObject item, string value) => item.SetValue(IconProperty, value);
    }
}

using System.Windows;

namespace Anemos.UI
{
    /// <summary>The icon of a tab, a button or a card title: a key of IconSet, and how it is drawn.</summary>
    public static class Glyph
    {
        public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Glyph), new PropertyMetadata(""));
        public static readonly DependencyProperty FinishProperty = DependencyProperty.RegisterAttached("Finish", typeof(IconFinish), typeof(Glyph), new PropertyMetadata(IconFinish.Metal));

        public static string GetIcon(DependencyObject item) => (string)item.GetValue(IconProperty);
        public static void SetIcon(DependencyObject item, string value) => item.SetValue(IconProperty, value);

        public static IconFinish GetFinish(DependencyObject item) => (IconFinish)item.GetValue(FinishProperty);
        public static void SetFinish(DependencyObject item, IconFinish value) => item.SetValue(FinishProperty, value);
    }
}

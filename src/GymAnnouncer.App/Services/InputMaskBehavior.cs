using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace GymAnnouncer.App.Services;

public enum InputMaskType
{
    None,
    Time, // HH:mm
    Date  // yyyy-MM-dd
}

public static class InputMaskBehavior
{
    public static readonly DependencyProperty MaskProperty =
        DependencyProperty.RegisterAttached(
            "Mask",
            typeof(InputMaskType),
            typeof(InputMaskBehavior),
            new PropertyMetadata(InputMaskType.None, OnMaskChanged));

    private static readonly DependencyProperty IsUpdatingProperty =
        DependencyProperty.RegisterAttached("IsUpdating", typeof(bool), typeof(InputMaskBehavior), new PropertyMetadata(false));

    public static InputMaskType GetMask(DependencyObject obj) => (InputMaskType)obj.GetValue(MaskProperty);
    public static void SetMask(DependencyObject obj, InputMaskType value) => obj.SetValue(MaskProperty, value);

    private static void OnMaskChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.TextBox tb) return;

        tb.PreviewTextInput -= OnPreviewTextInput;
        tb.TextChanged -= OnTextChanged;
        tb.LostFocus -= OnLostFocus;
        System.Windows.DataObject.RemovePastingHandler(tb, OnPaste);

        if ((InputMaskType)e.NewValue != InputMaskType.None)
        {
            tb.PreviewTextInput += OnPreviewTextInput;
            tb.TextChanged += OnTextChanged;
            tb.LostFocus += OnLostFocus;
            System.Windows.DataObject.AddPastingHandler(tb, OnPaste);
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox tb) return;
        var mask = GetMask(tb);
        if (mask == InputMaskType.None) return;

        // Allow only digits (separators are inserted automatically)
        if (!e.Text.All(char.IsDigit))
        {
            e.Handled = true;
        }
    }

    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(typeof(string)))
        {
            e.CancelCommand();
            return;
        }
        var text = (string)e.DataObject.GetData(typeof(string));
        if (!text.All(c => char.IsDigit(c) || c == ':' || c == '-'))
        {
            e.CancelCommand();
        }
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox tb) return;
        if ((bool)tb.GetValue(IsUpdatingProperty)) return;

        var mask = GetMask(tb);
        if (mask == InputMaskType.None) return;

        var digits = new string(tb.Text.Where(char.IsDigit).ToArray());
        string formatted = mask switch
        {
            InputMaskType.Time => FormatTimeDigits(digits),
            InputMaskType.Date => FormatDateDigits(digits),
            _ => tb.Text
        };

        if (formatted != tb.Text)
        {
            tb.SetValue(IsUpdatingProperty, true);
            tb.Text = formatted;
            tb.CaretIndex = formatted.Length;
            tb.SetValue(IsUpdatingProperty, false);
        }
    }

    private static void OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox tb) return;
        var mask = GetMask(tb);
        if (string.IsNullOrWhiteSpace(tb.Text)) return;

        var digits = new string(tb.Text.Where(char.IsDigit).ToArray());
        if (mask == InputMaskType.Time && digits.Length == 4)
        {
            int hh = Math.Clamp(int.Parse(digits[..2]), 0, 23);
            int mm = Math.Clamp(int.Parse(digits[2..4]), 0, 59);
            tb.Text = $"{hh:D2}:{mm:D2}";
        }
        else if (mask == InputMaskType.Date && digits.Length == 8)
        {
            int y = Math.Clamp(int.Parse(digits[..4]), 2000, 2100);
            int m = Math.Clamp(int.Parse(digits[4..6]), 1, 12);
            int d = Math.Clamp(int.Parse(digits[6..8]), 1, DateTime.DaysInMonth(y, m));
            tb.Text = $"{y:D4}-{m:D2}-{d:D2}";
        }
    }

    private static string FormatTimeDigits(string digits)
    {
        if (digits.Length > 4) digits = digits[..4];
        return digits.Length <= 2 ? digits : $"{digits[..2]}:{digits[2..]}";
    }

    private static string FormatDateDigits(string digits)
    {
        if (digits.Length > 8) digits = digits[..8];
        if (digits.Length <= 4) return digits;
        if (digits.Length <= 6) return $"{digits[..4]}-{digits[4..]}";
        return $"{digits[..4]}-{digits[4..6]}-{digits[6..]}";
    }
}

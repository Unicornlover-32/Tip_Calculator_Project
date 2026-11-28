using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TipCalculator.App.Behaviors;

/// <summary>Small helpers that make typing numbers quicker for the user.</summary>
public static class InputBehaviors
{
    /// <summary>Marks a box as holding something that isn't valid, so it is outlined in red.</summary>
    public static readonly DependencyProperty IsInvalidProperty = DependencyProperty.RegisterAttached(
        "IsInvalid", typeof(bool), typeof(InputBehaviors), new PropertyMetadata(false));

    /// <summary>Selects all the text when the box is entered, so a new number simply replaces the old one.</summary>
    public static readonly DependencyProperty SelectAllOnFocusProperty = DependencyProperty.RegisterAttached(
        "SelectAllOnFocus", typeof(bool), typeof(InputBehaviors), new PropertyMetadata(false, OnSelectAllOnFocusChanged));

    /// <summary>Pressing Enter moves to the next box, like Tab.</summary>
    public static readonly DependencyProperty EnterMovesNextProperty = DependencyProperty.RegisterAttached(
        "EnterMovesNext", typeof(bool), typeof(InputBehaviors), new PropertyMetadata(false, OnEnterMovesNextChanged));

    public static bool GetIsInvalid(DependencyObject element) => (bool)element.GetValue(IsInvalidProperty);

    public static void SetIsInvalid(DependencyObject element, bool value) => element.SetValue(IsInvalidProperty, value);

    public static bool GetSelectAllOnFocus(DependencyObject element) => (bool)element.GetValue(SelectAllOnFocusProperty);

    public static void SetSelectAllOnFocus(DependencyObject element, bool value) => element.SetValue(SelectAllOnFocusProperty, value);

    public static bool GetEnterMovesNext(DependencyObject element) => (bool)element.GetValue(EnterMovesNextProperty);

    public static void SetEnterMovesNext(DependencyObject element, bool value) => element.SetValue(EnterMovesNextProperty, value);

    private static void OnSelectAllOnFocusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
        {
            return;
        }

        box.GotKeyboardFocus -= SelectAll;
        box.PreviewMouseLeftButtonDown -= FocusOnFirstClick;
        if (e.NewValue is true)
        {
            box.GotKeyboardFocus += SelectAll;
            box.PreviewMouseLeftButtonDown += FocusOnFirstClick;
        }
    }

    private static void SelectAll(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box && !box.AcceptsReturn)
        {
            box.SelectAll();
        }
    }

    private static void FocusOnFirstClick(object sender, MouseButtonEventArgs e)
    {
        // The first click into a box selects everything; later clicks place the cursor as normal.
        if (sender is TextBox { IsKeyboardFocusWithin: false } box && !box.AcceptsReturn)
        {
            e.Handled = true;
            box.Focus();
        }
    }

    private static void OnEnterMovesNextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
        {
            return;
        }

        box.KeyDown -= MoveNextOnEnter;
        if (e.NewValue is true)
        {
            box.KeyDown += MoveNextOnEnter;
        }
    }

    private static void MoveNextOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox { AcceptsReturn: false } box)
        {
            e.Handled = true;
            box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TipCalculator.App.ViewModels;

namespace TipCalculator.App.Views;

/// <summary>The Staff tab.</summary>
public partial class StaffView : UserControl
{
    public StaffView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is StaffViewModel old)
        {
            old.FocusNameRequested -= FocusName;
        }

        if (e.NewValue is StaffViewModel current)
        {
            current.FocusNameRequested += FocusName;
        }
    }

    private void FocusName() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        });
}

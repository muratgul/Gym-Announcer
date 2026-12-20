using System.Windows.Input;
using GymAnnouncer.App.ViewModels;

namespace GymAnnouncer.App.Views;

public partial class DashboardView : System.Windows.Controls.UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }

    private void WorkoutWork_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DataContext is DashboardViewModel vm)
        {
            vm.AdjustWorkoutWork(e.Delta > 0 ? 5 : -5);
            e.Handled = true;
        }
    }

    private void WorkoutRest_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DataContext is DashboardViewModel vm)
        {
            vm.AdjustWorkoutRest(e.Delta > 0 ? 5 : -5);
            e.Handled = true;
        }
    }

    private void WorkoutRounds_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DataContext is DashboardViewModel vm)
        {
            vm.AdjustWorkoutRounds(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
        }
    }
}

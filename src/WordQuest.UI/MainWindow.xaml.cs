using System.Windows;
using System.Windows.Input;
using WordQuest.UI.ViewModels;

namespace WordQuest.UI;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key >= Key.D1 && e.Key <= Key.D9)
        {
            if (!vm.HotkeysEnabled) return;
            var index = e.Key - Key.D1;
            if (index >= 0 && index < vm.NavItems.Count)
            {
                vm.Navigate(vm.NavItems[index].Key);
                e.Handled = true;
            }
        }
    }
}

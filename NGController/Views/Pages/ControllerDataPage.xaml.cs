using NGController.SyncComponents;
using NLog;
using System.IO;
using System.Linq;
using System.Windows;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NGController.Views.Pages
{
    /// <summary>
    /// Interaction logic for DiscordPage.xaml
    /// </summary>
    public partial class ControllerDataPage : INavigableView<ViewModels.ControllerDataViewModel>
    {
        private static Logger Log = LogManager.GetCurrentClassLogger();
        public ViewModels.ControllerDataViewModel ViewModel { get; }

        private ISnackbarService Snackbar { get; set; }
        private SaveSync SaveSync { get; set; }

        public ControllerDataPage(ViewModels.ControllerDataViewModel viewModel, SaveSync saveSync, ISnackbarService snack)
        {
            this.SaveSync = saveSync;
            ViewModel = viewModel;
            DataContext = this;
            Snackbar = snack;
            InitializeComponent();
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            //Opens local plugins folder
        }

        private void TextBlock_Drop(object sender, DragEventArgs e)
        {
            //Verify Sandbox.sbc
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] droppedFiles = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (droppedFiles.Count() != 1)
                    return;

                string file = droppedFiles[0];


                string ext = Path.GetExtension(file);
                byte[] bytes = File.ReadAllBytes(file);

                if (ext == ".sbc" || ext == ".bak")
                {
                    if (!SaveSync.LoadOverride(ViewModel.SelectedSyncGroup, bytes))
                    {
                        Snackbar.Show("Sandbox Sync", $"Unable to import sync data! Servers in sync group {ViewModel.SelectedSyncGroup} are not Offline!", ControlAppearance.Danger, new SymbolIcon(SymbolRegular.ErrorCircle20), Snackbar.DefaultTimeOut);
                    }
                    else
                    {
                        Snackbar.Show("Sandbox Sync", $"Imported Save for sync group {ViewModel.SelectedSyncGroup} to Memory only! Start Servers to continue normal operations!", ControlAppearance.Success, new SymbolIcon(SymbolRegular.Check20), Snackbar.DefaultTimeOut);
                    }

                }
                else
                {
                    Log.Error("Not a .sbc or .bak file");
                    Snackbar.Show("Sandbox Sync", $"Unable to import sync data from {file}. Not a valid file", ControlAppearance.Danger, new SymbolIcon(SymbolRegular.ErrorCircle20), Snackbar.DefaultTimeOut);
                }

            }

        }
    }
}

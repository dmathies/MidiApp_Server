using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using MidiApp.Common;

namespace MidiApp
{
    /// <summary>
    /// Interaction logic for FixtureTypeManager.xaml
    /// </summary>
    public partial class FixtureTypeManager : AdonisUI.Controls.AdonisWindow
    {
        public ObservableCollection<MidiApp.Common.FixtureTypeDefinition> Types { get; set; } = new ObservableCollection<MidiApp.Common.FixtureTypeDefinition>();

        public FixtureTypeManager()
        {
            InitializeComponent();

            lstTypes.SelectionChanged += (s, e) => { LoadSelected(); };

            // populate from current catalog copy
            foreach (var def in MainWindow.FixtureCatalog.Values)
            {
                Types.Add(Clone(def));
            }

            lstTypes.ItemsSource = Types;

            if (Types.Count > 0)
                lstTypes.SelectedIndex = 0;
        }

        private MidiApp.Common.FixtureTypeDefinition Clone(MidiApp.Common.FixtureTypeDefinition src)
        {
            return new MidiApp.Common.FixtureTypeDefinition
            {
                Name = src.Name,
                PanRange = src.PanRange,
                TiltRange = src.TiltRange,
                PanInvert = src.PanInvert,
                TiltInvert = src.TiltInvert,
                PanDMXBase = src.PanDMXBase,
                TiltDMXBase = src.TiltDMXBase,
                ZoomDMXBase = src.ZoomDMXBase,
                IrisDMXBase = src.IrisDMXBase,
                ZoomMin = src.ZoomMin,
                ZoomMax = src.ZoomMax,
                IrisMin = src.IrisMin,
                IrisMax = src.IrisMax,
                PanOffset = src.PanOffset
            };
        }

        private void LoadSelected()
        {
            var sel = lstTypes.SelectedItem as FixtureTypeDefinition;
            if (sel == null) return;

            txtName.Text = sel.Name;
            txtPanRange.Text = sel.PanRange.ToString();
            txtTiltRange.Text = sel.TiltRange.ToString();
            txtPanBase.Text = sel.PanDMXBase.ToString();
            txtTiltBase.Text = sel.TiltDMXBase.ToString();
            txtZoomBase.Text = sel.ZoomDMXBase.ToString();
            chkPanInvert.IsChecked = sel.PanInvert;
            chkTiltInvert.IsChecked = sel.TiltInvert;
            txtZoomMin.Text = sel.ZoomMin.ToString();
            txtZoomMax.Text = sel.ZoomMax.ToString();
        }

        private void SaveSelectedToModel()
        {
            var sel = lstTypes.SelectedItem as FixtureTypeDefinition;
            if (sel == null) return;

            sel.Name = txtName.Text;
            double.TryParse(txtPanRange.Text, out double panR);
            double.TryParse(txtTiltRange.Text, out double tiltR);
            int.TryParse(txtPanBase.Text, out int panB);
            int.TryParse(txtTiltBase.Text, out int tiltB);
            int.TryParse(txtZoomBase.Text, out int zoomB);
            double.TryParse(txtZoomMin.Text, out double zmin);
            double.TryParse(txtZoomMax.Text, out double zmax);
            sel.PanRange = panR;
            sel.TiltRange = tiltR;
            sel.PanDMXBase = panB;
            sel.TiltDMXBase = tiltB;
            sel.ZoomDMXBase = zoomB;
            sel.PanInvert = chkPanInvert.IsChecked == true;
            sel.TiltInvert = chkTiltInvert.IsChecked == true;
            sel.ZoomMin = zmin;
            sel.ZoomMax = zmax;

            // refresh listbox
            var idx = lstTypes.SelectedIndex;
            lstTypes.Items.Refresh();
            lstTypes.SelectedIndex = idx;
        }

        private void btnNew_Click(object sender, RoutedEventArgs e)
        {
            var def = new FixtureTypeDefinition { Name = "NewType", PanRange = 540.0, TiltRange = 270.0, PanDMXBase = 1, TiltDMXBase = 3, ZoomDMXBase = 30 };
            Types.Add(def);
            lstTypes.SelectedItem = def;
            lstTypes.ScrollIntoView(def);
        }

        private void btnDelete_Click(object sender, RoutedEventArgs e)
        {
            var sel = lstTypes.SelectedItem as FixtureTypeDefinition;
            if (sel == null) return;
            if (MessageBox.Show($"Delete fixture type '{sel.Name}'?", "Confirm", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Types.Remove(sel);
            }
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void btnSave_Click(object sender, RoutedEventArgs e)
        {
            // save any pending edits
            SaveSelectedToModel();

            // validate uniqueness
            var uniques = Types.Select(t => t.Name).Where(n => !string.IsNullOrEmpty(n)).ToList();
            if (uniques.Count != uniques.Distinct(StringComparer.OrdinalIgnoreCase).Count())
            {
                MessageBox.Show("Fixture type names must be unique.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // persist back to MainWindow catalog
            MainWindow.FixtureCatalog.Clear();
            foreach (var t in Types)
            {
                MainWindow.FixtureCatalog[t.Name] = t;
            }

            // persist to resources
            try
            {
                var wnd = Application.Current.MainWindow as MainWindow;
                wnd?.PersistFixtureTypesToResources();
            }
            catch { }

            DialogResult = true;
            Close();
        }
    }
}

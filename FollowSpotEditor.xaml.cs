using System;
using System.Linq;
using System.Windows;

namespace MidiApp
{
    public partial class FollowSpotEditor : AdonisUI.Controls.AdonisWindow
    {
        public Follow_Spot Spot { get; private set; }
        public bool DeleteRequested { get; private set; }

        public FollowSpotEditor()
        {
            InitializeComponent();
            cmbBar.ItemsSource = new object[] { -1, 0, 1, 2, 3 };
            cmbFixture.ItemsSource = Follow_Spot.GetAvailableFixtureTypes();
        }

        public void LoadFromSpot(Follow_Spot s)
        {
            Spot = s;
            txtHead.Text = s.Head.ToString();
            txtUniverse.Text = (s.Universe).ToString();
            txtAddress.Text = s.Address.ToString();
            txtXOffset.Text = s.Location.X.ToString();
            txtPanOffset.Text = s.PanOffset.ToString();
            cmbFixture.SelectedItem = s.FixtureTypeName;
            cmbBar.SelectedItem = s.Bar;
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }

        private void btnDelete_Click(object sender, RoutedEventArgs e)
        {
            var r = MessageBox.Show("Delete this head?", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r == MessageBoxResult.Yes)
            {
                DeleteRequested = true;
                this.DialogResult = true;
                this.Close();
            }
        }

        private void btnOk_Click(object sender, RoutedEventArgs e)
        {
            // basic range checks
            if (!int.TryParse(txtHead.Text, out int head) || head < 0)
            {
                MessageBox.Show("Invalid head number", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!int.TryParse(txtUniverse.Text, out int u) || u < 1)
            {
                MessageBox.Show("Invalid universe. Must be >= 1.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!int.TryParse(txtAddress.Text, out int a) || a < 1 || a > 512)
            {
                MessageBox.Show("Invalid address. Must be 1..512.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!double.TryParse(txtXOffset.Text, out double xoff))
            {
                MessageBox.Show("Invalid X offset", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!double.TryParse(txtPanOffset.Text, out double poff))
            {
                MessageBox.Show("Invalid pan offset", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // apply
            Spot.Head = head;
            Spot.Universe = u;
            Spot.Address = a;
            Spot.Location = new System.Windows.Media.Media3D.Point3D(xoff, Spot.Location.Y, Spot.Location.Z);
            Spot.PanOffset = poff;
            if (cmbFixture.SelectedItem is string ft) Spot.setFixtureType(ft);
            if (cmbBar.SelectedItem is int b) Spot.Bar = b;

            this.DialogResult = true;
            this.Close();
        }
    }
}

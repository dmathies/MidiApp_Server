using System;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace MidiApp
{
    public partial class SettingsWindow : AdonisUI.Controls.AdonisWindow
    {
        public int? TxPort { get; private set; }
        public int? RxPort { get; private set; }

        public SettingsWindow(int? currentTx = null, int? currentRx = null)
        {
            InitializeComponent();
            // Designer guard: stop runtime-only initialization when opened in Visual Studio designer
            if (DesignerProperties.GetIsInDesignMode(this))
                return;
            if (currentTx.HasValue) txtOscTxPort.Text = currentTx.Value.ToString();
            if (currentRx.HasValue) txtOscRxPort.Text = currentRx.Value.ToString();
            // populate from AppResources when available
            try
            {
                var res = MainWindow.AppResources;
                if (res != null)
                {
                    try { ipv4MagicQ.Address = (string)res.Network.MAgicQIP; } catch { }
                    try { txtOscRxPort.Text = res.Network.osc.RXPort.ToString(); } catch { }
                    try { txtOscTxPort.Text = res.Network.osc.TXPort.ToString(); } catch { }

                    try { cmbArtNetRxIP.Text = (string)res.Network.ArtNet.RXIP; } catch { }
                    //try { cmbArtNetRxMask.Text = (string)res.Network.ArtNet.RXSubNetMask; } catch { }
                    try { ipv4ArtNetTx.Address = (string)res.Network.ArtNet.TXIP; } catch { }
                    try { ipv4ArtNetTxMask.Address = (string)res.Network.ArtNet.TXSubNetMask; } catch { }
                    try { chkBroadcast.IsChecked = (bool)res.Network.ArtNet.Broadcast; } catch { }
                    try { txtUniverse.Text = res.Network.ArtNet.Universe.ToString(); } catch { }
                }
            }
            catch { }

            // centering will be handled after Loaded once layout is complete
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                // populate network interface list like MainWindow
                var addresses = MainWindow.GetAddressesFromInterfaceType().ToArray();
                var displayList = addresses.Select(t => new MainWindow.InterfaceAddress { Address = t.Address, NetMask = t.NetMask }).ToList();
                cmbArtNetRxIP.ItemsSource = displayList;

                // masks list - distinct
                var masks = displayList.Select(d => d.NetMask.ToString()).Distinct().ToList();
                //cmbArtNetRxMask.ItemsSource = masks;

                // set initial selections from AppResources
                try
                {
                    var res = MainWindow.AppResources;
                    if (res != null)
                    {
                        try { ipv4MagicQ.Address = (string)res.Network.MAgicQIP; } catch { }
                        try {
                            var rxip = (string)res.Network.ArtNet.RXIP;
                            var rxmask = (string)res.Network.ArtNet.RXSubNetMask;
                            var found = displayList.FirstOrDefault(x => x.Address.ToString() == rxip && x.NetMask.ToString() == rxmask);
                            if (found != null)
                                cmbArtNetRxIP.SelectedItem = found;
                            else if (!string.IsNullOrEmpty(rxip))
                                cmbArtNetRxIP.SelectedItem = displayList.FirstOrDefault(x => x.Address.ToString() == rxip);
                        } catch { }
                        try { ipv4ArtNetTxMask.Address = (string)res.Network.ArtNet.TXSubNetMask; } catch { }
                        try { ipv4ArtNetTx.Address = (string)res.Network.ArtNet.TXIP; } catch { }
                        try { ipv4ArtNetTxMask.Address = (string)res.Network.ArtNet.TXSubNetMask; } catch { }
                        try { chkSameTx.IsChecked = (string)res.Network.ArtNet.TXIP == (string)res.Network.ArtNet.RXIP && (string)res.Network.ArtNet.TXSubNetMask == (string)res.Network.ArtNet.RXSubNetMask; } catch { }
                    try { txtMidiDevice.Text = (string)res.Midi.DeviceName; } catch { }
                    try { cmbLogLevel.ItemsSource = new[] { "Debug", "Info", "Error" }; cmbLogLevel.SelectedItem = (string)res.Logging?.Level ?? "Error"; } catch { cmbLogLevel.ItemsSource = new[] { "Debug", "Info", "Error" }; cmbLogLevel.SelectedItem = "Error"; }
                    }
                }
                catch { }

            // Center after layout has been performed. Use Render priority to ensure ActualWidth/Height are ready.
            try
            {
                this.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (this.Owner != null)
                        {
                            double left = this.Owner.Left + (this.Owner.Width - this.ActualWidth) / 2;
                            double top = this.Owner.Top + (this.Owner.Height - this.ActualHeight) / 2;

                            // clamp to visible screen bounds
                            var screen = System.Windows.SystemParameters.WorkArea;
                            if (left < screen.Left) left = screen.Left;
                            if (top < screen.Top) top = screen.Top;
                            if (left + this.ActualWidth > screen.Right) left = screen.Right - this.ActualWidth;
                            if (top + this.ActualHeight > screen.Bottom) top = screen.Bottom - this.ActualHeight;

                            this.Left = left;
                            this.Top = top;
                        }
                        else
                        {
                            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                        }
                    }
                    catch { }
                }), System.Windows.Threading.DispatcherPriority.Render);
            }
            catch { }
            }
            catch { }
        }

        private void chkSameTx_Checked(object sender, RoutedEventArgs e)
        {
            // copy RX to TX and disable TX controls
            if (cmbArtNetRxIP.SelectedItem is MainWindow.InterfaceAddress ia)
            {
                ipv4ArtNetTx.Address = ia.Address.ToString();
                ipv4ArtNetTxMask.Address = ia.NetMask.ToString();
            }
            ipv4ArtNetTx.IsEnabled = false;
            ipv4ArtNetTxMask.IsEnabled = false;
        }

        private void chkSameTx_Unchecked(object sender, RoutedEventArgs e)
        {
            ipv4ArtNetTx.IsEnabled = true;
            ipv4ArtNetTxMask.IsEnabled = true;
        }

        private void cmbArtNetRxIP_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbArtNetRxIP.SelectedItem is MainWindow.InterfaceAddress ia)
            {
                // if TX is same as RX (disabled), update TX fields
                if (chkSameTx.IsChecked == true)
                {
                    ipv4ArtNetTx.Address = ia.Address.ToString();
                    ipv4ArtNetTxMask.Address = ia.NetMask.ToString();
                }
            }
        }

        private void btnOk_Click(object sender, RoutedEventArgs e)
        {
            if (int.TryParse(txtOscTxPort.Text, out int ptx)) TxPort = ptx;
            if (int.TryParse(txtOscRxPort.Text, out int prx)) RxPort = prx;
            // validate and write back to AppResources.Network
            try
            {
                if (MainWindow.AppResources == null) MainWindow.AppResources = new Newtonsoft.Json.Linq.JObject();
                if (MainWindow.AppResources.Network == null) MainWindow.AppResources.Network = new Newtonsoft.Json.Linq.JObject();

                MainWindow.AppResources.Network.MAgicQIP = ipv4MagicQ.Address;

                if (int.TryParse(txtOscRxPort.Text, out int r))
                {
                    if (MainWindow.AppResources.Network.osc == null) MainWindow.AppResources.Network.osc = new Newtonsoft.Json.Linq.JObject();
                    MainWindow.AppResources.Network.osc.RXPort = r;
                }

                if (int.TryParse(txtOscTxPort.Text, out int t))
                {
                    if (MainWindow.AppResources.Network.osc == null) MainWindow.AppResources.Network.osc = new Newtonsoft.Json.Linq.JObject();
                    MainWindow.AppResources.Network.osc.TXPort = t;
                }

                // MIDI - persist immediately so this value is saved even if later updates fail
                try
                {
                    if (MainWindow.AppResources.Midi == null) MainWindow.AppResources.Midi = new Newtonsoft.Json.Linq.JObject();
                    MainWindow.AppResources.Midi.DeviceName = txtMidiDevice.Text;

                    // attempt to save right away and report any error
                    var mwSave = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w is MainWindow) as MainWindow;
                    try
                    {
                        mwSave?.saveAppResource();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Failed to save MIDI device to resource file:\n" + ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
                catch { }

                // Logging level
                try
                {
                    if (MainWindow.AppResources.Logging == null) MainWindow.AppResources.Logging = new Newtonsoft.Json.Linq.JObject();
                    MainWindow.AppResources.Logging.Level = (string)(cmbLogLevel.SelectedItem ?? "Error");
                }
                catch { }

                // ArtNet
                if (MainWindow.AppResources.Network.ArtNet == null) MainWindow.AppResources.Network.ArtNet = new Newtonsoft.Json.Linq.JObject();
                // Save RX IP and mask as strings. SelectedItem is an InterfaceAddress wrapper.
                try
                {
                    if (cmbArtNetRxIP.SelectedItem is MainWindow.InterfaceAddress ia)
                    {
                        MainWindow.AppResources.Network.ArtNet.RXIP = ia.Address.ToString();
                        MainWindow.AppResources.Network.ArtNet.RXSubNetMask = ia.NetMask.ToString();
                    }
                    else
                    {
                        // fallback: store the SelectedItem string representation
                        MainWindow.AppResources.Network.ArtNet.RXIP = cmbArtNetRxIP.SelectedItem?.ToString();
                    }
                }
                catch { }

                MainWindow.AppResources.Network.ArtNet.TXIP = ipv4ArtNetTx.Address;
                MainWindow.AppResources.Network.ArtNet.TXSubNetMask = ipv4ArtNetTxMask.Address;
                MainWindow.AppResources.Network.ArtNet.Broadcast = chkBroadcast.IsChecked == true;
                if (int.TryParse(txtUniverse.Text, out int u)) MainWindow.AppResources.Network.ArtNet.Universe = u;

                // save file
                var mw = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w is MainWindow) as MainWindow;
                mw?.saveAppResource();
            }
            catch { }

            DialogResult = true;
            Close();
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
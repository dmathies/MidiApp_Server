using Haukcode.ArtNet.Packets;
using Haukcode.ArtNet.Sockets;
using Haukcode.Sockets;
using MidiApp.Common;
using Rug.Osc;
using Sanford.Multimedia;
using Sanford.Multimedia.Midi;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using InputDevice = Sanford.Multimedia.Midi.InputDevice;

namespace MidiApp
{

    // (RedirectingBinder removed - BinaryFormatter usage replaced with JSON envelopes)

    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : AdonisUI.Controls.AdonisWindow
    {
        public static bool IsAppExiting = false;

        // Simple wrapper so WPF bindings can target named properties (tuples cause binding issues)
        public class InterfaceAddress
        {
            public IPAddress Address { get; set; }
            public IPAddress NetMask { get; set; }
            public string Display => Address != null ? $"{Address} / {NetMask}" : string.Empty;
            public override string ToString() => Display;
        }

        private void btnAddFSpotType_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new FixtureTypeManager
                {
                    Owner = this
                };
                if (dlg.ShowDialog() == true)
                {
                    // reload catalog (already saved by dialog)
                    LoadFixtureTypesFromResources();
                    // refresh UI where fixture type names may be shown
                    FollowSpot_dataGrid.Items.Refresh();
                }
            }
            catch (Exception ex)
            {
                Log(ex, "Failed to open Fixture Type Manager");
            }
        }

        private void PersistSpotsToResources()
        {
            try
            {
                if (AppResources == null) AppResources = new Newtonsoft.Json.Linq.JObject();
                var lights = new Newtonsoft.Json.Linq.JArray();
                foreach (var s in m_spots)
                {
                    dynamic item = new Newtonsoft.Json.Linq.JObject();
                    item.Head = s.Head;
                    item.Universe = s.Universe;
                    item.Address = s.Address;
                    item.Fixture = new Newtonsoft.Json.Linq.JObject();
                    item.Fixture.Value = s.FixtureTypeName;
                    item.Bar = s.Bar;
                    item.XOffset = s.Location.X;
                    lights.Add(item);
                }
                AppResources.Lights = lights;
                saveAppResource();
                // Notify connected clients that configuration changed
                try { NotifyClientsConfigure(); } catch { }
            }
            catch (Exception ex)
            {
                Log(ex, "Failed to persist spots to resources");
            }
        }

        public void NotifyClientsConfigure()
        {
            try
            {
                // serialize current resources
                string resource = Newtonsoft.Json.JsonConvert.SerializeObject(getAppResource());
                byte[] body = Encoding.UTF8.GetBytes(resource);
                int length = body.Length;

                for (int i = 0; i < clientHandlers.Length; i++)
                {
                    ClientHandler ch = clientHandlers[i];
                    if (ch == null) continue;

                    try
                    {
                        Socket client = ch.getClient();
                        if (client == null || !client.Connected) continue;

                        byte[] op_buffer = new byte[length + 4];
                        op_buffer[0] = (byte)MidiApp.Common.MessageType.ConfigureClient; // 1
                        op_buffer[1] = (byte)(length / 256);
                        op_buffer[2] = (byte)(length & 0xFF);
                        op_buffer[3] = (byte)(i); // client slot id (0-based)

                        Array.Copy(body, 0, op_buffer, 4, length);

                        client.Send(op_buffer, length + 4, SocketFlags.None);
                    }
                    catch (Exception ex)
                    {
                        try { ch.shutdown(); } catch { }
                        Log(ex, $"Failed to send ConfigureClient to client {i}, shutting down connection");
                    }
                }
            }
            catch (Exception ex)
            {
                Log(ex, "Failed to notify clients of configuration change");
            }
        }

        private void FollwSpot_dataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            try
            {
                if (FollowSpot_dataGrid.SelectedItem is Follow_Spot spot)
                {
                    var dlg = new FollowSpotEditor
                    {
                        Owner = this
                    };
                    dlg.LoadFromSpot(spot);
                    var res = dlg.ShowDialog();
                    if (res == true)
                    {
                        if (dlg.DeleteRequested)
                        {
                            m_spots.Remove(spot);
                        }
                        // persist m_spots to resources
                        PersistSpotsToResources();
                        FollowSpot_dataGrid.Items.Refresh();
                    }
                }
            }
            catch (Exception ex)
            {
                Log(ex, "Failed to open spot editor");
            }
        }



        private void LoadLoggingSettingsFromResources()
        {
            try
            {
                if (AppResources != null)
                {
                    try
                    {
                        string lvl = (string)AppResources.Logging?.Level;
                        if (!string.IsNullOrEmpty(lvl))
                        {
                            if (Enum.TryParse<LogLevel>(lvl, true, out var parsed))
                                _logLevel = parsed;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        /// <summary>
        /// Read network settings from AppResources and apply them to in-memory fields.
        /// Does not start/stop listeners — call RestartNetwork to apply runtime changes.
        /// </summary>
        public void LoadNetworkSettingsFromResources()
        {
            try
            {
                if (AppResources == null)
                    return;

                try { MQ_IPAddress = IPAddress.Parse((string)AppResources.Network.MAgicQIP); } catch { }

                try { ARTNET_RXIPAddress = IPAddress.Parse((string)AppResources.Network.ArtNet.RXIP); } catch { }
                try { ARTNET_RXSubNetMask = IPAddress.Parse((string)AppResources.Network.ArtNet.RXSubNetMask); } catch { }
                try { ARTNET_TXIPAddress = IPAddress.Parse((string)AppResources.Network.ArtNet.TXIP); } catch { }
                try { ARTNET_TXSubNetMask = IPAddress.Parse((string)AppResources.Network.ArtNet.TXSubNetMask); } catch { }
                try { ARTNET_TXUseBroadcast = (bool)AppResources.Network.ArtNet.Broadcast; } catch { }
                try { ARTNET_TXUniverse = (int)AppResources.Network.ArtNet.Universe; } catch { }
            }
            catch { }
        }

        /// <summary>
        /// Restart OSC (receiver/sender), TCP listener and ArtNet sockets using current AppResources values.
        /// </summary>
        public void RestartNetwork()
        {
            StopNetwork();
            StartNetwork();
        }

        /// <summary>
        /// Create/refresh OSC sender/receiver based on AppResources settings.
        /// Safe to call multiple times; will dispose existing endpoints and handle port-in-use.
        /// </summary>
        private void setupMQListener()
        {
            try
            {
                // dispose existing
                try { receiver?.Close(); } catch { }
                receiver = null;
                try { sender?.Close(); } catch { }
                sender = null;

                // determine ports
                int rxPort = 0, txPort = 0;
                try { rxPort = (int)AppResources.Network.osc.RXPort; } catch { rxPort = 8000; }
                try { txPort = (int)AppResources.Network.osc.TXPort; } catch { txPort = 8000; }

                // Ensure MQ_IPAddress is set
                try { if (MQ_IPAddress == null) MQ_IPAddress = IPAddress.Parse((string)AppResources.Network.MAgicQIP); } catch { }

                // if RX port already in use on this machine, log and skip receiver creation
                try
                {
                    var active = IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners();
                    if (active.Any(ep => ep.Port == rxPort))
                    {
                        Log($"OSC RX port {rxPort} already in use; not starting OSC receiver.");
                    }
                    else
                    {
                        try
                        {
                            receiver = new OscReceiver(rxPort);
                            receiver.Connect();
                            Log($"OSC receiver started on port {rxPort}");
                        }
                        catch (Exception ex)
                        {
                            try { receiver?.Close(); } catch { }
                            receiver = null;
                            Log(ex, $"Failed to start OSC receiver on port {rxPort}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log(ex, "Failed while checking UDP listeners for OSC");
                }

                // create sender if we have a target IP
                try
                {
                    if (MQ_IPAddress != null && txPort > 0)
                    {
                            try
                            {
                                sender = new OscSender(MQ_IPAddress, txPort);
                                sender.Connect();
                                Log($"OSC sender connected to {MQ_IPAddress}:{txPort}");
                                sender.Send(new OscMessage("/feedback/pb+exec"));
                                sender.WaitForAllMessagesToComplete();
                        }
                        catch (Exception ex)
                        {
                            try { sender?.Close(); } catch { }
                            sender = null;
                            Log(ex, $"Failed to connect OSC sender to {MQ_IPAddress}:{txPort}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log(ex, "Failed while creating OSC sender");
                }
            }
            catch (Exception ex)
            {
                Log(ex, "setupMQListener: unexpected error");
            }
        }

        public bool StopNetwork()
        {
            bool success = true;
            try
            {
                // stop existing OSC receiver/sender
                try { receiver?.Dispose(); } catch { }
                receiver = null;
                try { sender?.Dispose(); } catch { }
                sender = null;
                // signal listener thread to stop and wait briefly
                try
                {
                    if (oscCancellationTokenSource != null)
                    {
                        try { oscCancellationTokenSource.Cancel(); } catch { }
                    }

                    if (OSC_ListenerThread != null && OSC_ListenerThread.IsAlive)
                    {
                        try { OSC_ListenerThread.Join(500); } catch { }
                    }
                }
                catch { }

                // stop TCP listener
                try
                {
                    if (listener != null)
                    {
                        try { listener.Close(); } catch { }
                        listener = null;
                    }
                    if (listenThread != null)
                    {
                        try { listenThread.Interrupt(); } catch { }
                        listenThread = null;
                    }
                }
                catch {
                    Log("Exception when stopping OSC networking...");
                    success= false;
                }

                // stop artnet
                StopArtNetListener();
            }catch {
                Log("Exception when stopping ArtNet networking...");
                success = false;
            }

            return success;
        }

        public bool StartNetwork()
        {
            bool success = true;
            try
            {
                // AppResources was already updated by SettingsWindow
                Log("Starting networking...");
                Log("Starting OSC receiver/sender...");

                // reload values from resources
                LoadNetworkSettingsFromResources();

                // restart components
                try
                {
                    setupMQListener();

                    // ensure ListenLoop thread is running
                    try
                    {
                        //if (OSC_ListenerThread != null)
                        //{
                        //    try { OSC_ListenerThread.Abort(); } catch { }
                        //    OSC_ListenerThread = null;
                        //}
                        // Start the OSC listen loop if it's not already running.
                        // Avoid calling Thread.Abort() because that causes ThreadAbortException
                        // while the receiver is blocked in Receive(). Create the thread only
                        // when there is no alive thread.
                        if (OSC_ListenerThread == null || !OSC_ListenerThread.IsAlive)
                        {
                            // create a cancellation source for the listener thread
                            try { oscCancellationTokenSource?.Dispose(); } catch { }
                            oscCancellationTokenSource = new CancellationTokenSource();

                            OSC_ListenerThread = new Thread(new ThreadStart(ListenLoop))
                            {
                                IsBackground = true,
                                Name = "OSC Listener Loop"
                            };
                            OSC_ListenerThread.Start();
                        }
                    }
                    catch (Exception ex)
                    {
                        success = false;
                        Log(ex, "Failed to start OSC ListenLoop thread.");
                    }
                }
                catch (Exception ex) {
                    success = false;
                    Log(ex, "Failed to start OSC receiver/sender.");
                }

                try
                {
                    // restart TCP listener for clients
                    if (MQ_IPAddress != null)
                    {
                        try { StartListening(MQ_IPAddress); }
                        catch (Exception ex) { success = false; Log(ex, "Failed to start TCP listener."); }
                    }
                }
                catch (Exception ex)
                {
                    success = false;
                    Log(ex, "Failed to start TCP listener.");
                }

                try
                {
                    Log("Starting ArtNet listener...");
                    if (StartArtNetListener())
                        Log("ArtNet listener started.");
                    else
                    {
                        Log("ArtNet listener failed to start.");
                        success= false;
                    }
                }
                catch (Exception ex)
                {
                    success = false;
                    Log(ex, "Exception when Starting ArtNet listener.");
                }
            }
            catch { }
            if (success)
                Log("Network start complete.");

            return success;
        }

        public bool StartMidi()
        {
            try
            {
                Log("Starting MIDI devices...");
                // try to open devices based on configured device name
                for (var d = 0; d < InputDevice.DeviceCount; d++)
                {
                    try
                    {
                        var caps = InputDevice.GetDeviceCapabilities(d);
                        if (caps.name.Contains(MIDI_DEVICE_NAME))
                        {
                            inDevice = new InputDevice(d);
                            break;
                        }
                    }
                    catch (Exception ex) { Log(ex, "Error enumerating MIDI inputs"); }
                }

                for (var d = 0; d < OutputDevice.DeviceCount; d++)
                {
                    try
                    {
                        var caps = OutputDevice.GetDeviceCapabilities(d);
                        if (caps.name.Contains(MIDI_DEVICE_NAME))
                        {
                            outDevice = new OutputDevice(d);
                            break;
                        }
                    }
                    catch (Exception ex) { Log(ex, "Error enumerating MIDI outputs"); }
                }

                if (inDevice != null)
                {
                    inDevice.Error += new EventHandler<ErrorEventArgs>(inDevice_Error);
                    inDevice.ChannelMessageReceived += HandleChannelMessageReceived;
                    inDevice.SysCommonMessageReceived += HandleSysCommonMessageReceived;
                    inDevice.SysExMessageReceived += HandleSysExMessageReceived;
                    inDevice.SysRealtimeMessageReceived += HandleSysRealtimeMessageReceived;
                    if (!MIDI_DEVICE_NAME.Contains("Loop"))
                        inDevice.StartRecording();

                    Log("MIDI devices started.");
                    return true;
                }
                else
                {
                    Log("Failed to start MIDI devices");
                }

            }
            catch (Exception ex)
            {
                Log(ex, "Failed to start MIDI devices");
            }

            context?.Post(delegate (object dummy)
                {
                    ActivityLED.Fill = RedFill;
                }, null);
            return false;
        }

        public bool RestartMidi()
        {
            try
            {
                Log("Restarting MIDI devices...");
                try { inDevice?.Close(); } catch { }
                try { outDevice?.Close(); } catch { }
                inDevice = null;
                outDevice = null;
                var ok = StartMidi();
                Log(ok ? "MIDI restart complete." : "MIDI restart failed.");
                return ok;
            }
            catch (Exception ex)
            {
                Log(ex, "Exception during MIDI restart");
                return false;
            }
        }

        private LogWindow _logWindow;
        private List<string> _allLogLines = new List<string>();
        public enum LogLevel { Debug = 0, Info = 1, Error = 2 }
        private LogLevel _logLevel = LogLevel.Error;
        // Clear in-memory log buffer and update UI
        public void ClearLogs()
        {
            try
            {
                _allLogLines.Clear();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { lastlogmessage.Content = string.Empty; } catch { }
                    _logWindow?.SetTextSafe(string.Empty);
                }));
            }
            catch { }
        }
        public void Log(string message)
        {
            Log("INFO", message);
        }

        public void LogInfo(string message)
        {
            Log("INFO", message);
        }

        public void LogDebug(string message)
        {
            Log("DEBUG", message);
        }

        public void Log(string type, string message)
        {
            try
            {
                // determine severity from type string
                LogLevel msgLevel = LogLevel.Info;
                if (string.Equals(type, "DEBUG", StringComparison.OrdinalIgnoreCase)) msgLevel = LogLevel.Debug;
                else if (string.Equals(type, "ERROR", StringComparison.OrdinalIgnoreCase)) msgLevel = LogLevel.Error;

                // filter messages based on configured log level
                if (msgLevel < _logLevel)
                    return;

                // set lastlogmessage first line (message only)
                string firstLine = message?.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                Dispatcher.BeginInvoke(new Action(() => { lastlogmessage.Content = firstLine; }));

                // format with timestamp and severity for detailed log
                string formatted = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{type}] {message}";
                // always keep master log list
                try
                {
                    _allLogLines.Add(formatted);
                    if (_allLogLines.Count > 5000) _allLogLines.RemoveAt(0);
                }
                catch { }

                // append to log window if open
                _logWindow?.AppendLineSafe(formatted);
            }
            catch { }
        }

        public void Log(Exception ex, string message = null)
        {
            try
            {
                // Exceptions should always be logged regardless of configured level
                string header = message ?? ex.Message;
                // main window shows only the first line of header
                string firstLine = header?.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                Dispatcher.BeginInvoke(new Action(() => { lastlogmessage.Content = firstLine; }));

                string formattedHeader = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [ERROR] {header} - {ex.Message}";
                string details = ex.ToString();
                try
                {
                    _allLogLines.Add(formattedHeader + "\r\n" + details);
                    if (_allLogLines.Count > 5000) _allLogLines.RemoveAt(0);
                }
                catch { }

                _logWindow?.AppendLineSafe(formattedHeader + "\r\n" + details);
            }
            catch { }
        }

        private void button_showlog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_logWindow == null)
                {
                    _logWindow = new LogWindow
                    {
                        Owner = this
                    };
                    _logWindow.Closed += (s, ev) => { _logWindow = null; };
                    _logWindow.Show();
                    // flush any buffered logs into the new window
                    try
                    {
                        foreach (var line in _allLogLines)
                            _logWindow.AppendLineSafe(line);
                    }
                    catch { }
                }
                else
                {
                    _logWindow.Activate();
                }
            }
            catch { }
        }

        private void button_settings_Click(object event_sender, RoutedEventArgs e)
        {
            try
            {
                // show modal settings window but don't block background threads
                var settings = new SettingsWindow
                {
                    Owner = this
                };

                var result = settings.ShowDialog();
                if (result == true)
                {
                    // reload and restart network components (OSC, TCP listener, ArtNet)
                    try
                    {
                        // AppResources was already updated by SettingsWindow
                        Log("Restarting network...");
                        LoadNetworkSettingsFromResources();
                        RestartNetwork();
                        // reload MIDI device setting and restart MIDI
                        LoadMidiSettingsFromResources();
                        RestartMidi();
                        // reload logging level so new setting takes effect
                        LoadLoggingSettingsFromResources();
                        Log("Network restart complete.");
                    }
                    catch { }
                }
            }
            catch { }
        }

        private string MIDI_DEVICE_NAME;

        private void LoadMidiSettingsFromResources()
        {
            try
            {
                if (AppResources != null)
                {
                    try { MIDI_DEVICE_NAME = (string)AppResources.Midi.DeviceName; } catch { }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(MIDI_DEVICE_NAME))
            {
#if DEBUG
                MIDI_DEVICE_NAME = "LoopBe";
#else
                MIDI_DEVICE_NAME = "X-TOUCH";
#endif
            }
        }

        public bool UpdateResourceMidiDeviceName(string deviceName)
        {
            try
            {
                if (AppResources == null)
                {
                    AppResources = new Newtonsoft.Json.Linq.JObject();
                }

                if (AppResources.Midi == null)
                {
                    AppResources.Midi = new Newtonsoft.Json.Linq.JObject();
                }

                AppResources.Midi.DeviceName = deviceName;
                saveAppResource();
                return true;
            }
            catch (Exception ex)
            {
                Log(ex, "Failed to update MIDI device in resource file");
                return false;
            }
        }



        public OscSender sender;
        public OscReceiver receiver;

        public const int SysExBufferSize = 128;

        public InputDevice inDevice = null;
        public OutputDevice outDevice = null;

        public Thread OSC_ListenerThread = null;
        private CancellationTokenSource oscCancellationTokenSource = null;
        public Thread activity_Thread = null;
        public Thread FSactivity_Thread = null;
        public Thread ArtNetactivity_Thread = null;
        public ArtNetSocket m_socket = null;
        public ArtNetSocket m_TXsocket = null;
        public static List<Follow_Spot> m_spots = new List<Follow_Spot>();

        // Runtime fixture catalog loaded from resources.json
        public static Dictionary<string, MidiApp.Common.FixtureTypeDefinition> FixtureCatalog = new Dictionary<string, MidiApp.Common.FixtureTypeDefinition>(StringComparer.OrdinalIgnoreCase);

        public Thread mqConnection_Thread = null;

        public string resourceFileName = @"resources.json";
        public static dynamic AppResources;
        public Thread m_ResourceLoader_Thread = null;

        Dictionary<string, int> attributes = new Dictionary<string, int>();

        string[] attributeNames = {"Dimmer", "Dim Mode", "Shutter", "Iris", "Pan", "Tilt", "Col1", "Col2",
                                    "Gobo1", "Gobo2", "Rotate1", "Rotate2", "Focus", "Zoom", "FX1 Prism",
                                    "FX2", "Cyan/Red", "Magenta/Green", "Yellow/Blue", "Col Mix / White", "Cont1 (Lamp on/off)", "Cont2 (Reset)", "Macro", "Macro2",
                                    "CTC", "CTO", "Col3 Speed", "Col4 (Amber)", "Gobo3", "Gobo4", "Gobo Rotate 3", "Prism Rot",
                                    "Frost1", "Frost2", "FX3", "FX4", "FX5", "FX6", "FX7", "FX8",
                                    "Cont3 (Beamm Speed)", "Cont4", "Cont5", "Cont6", "Cont7", "Cont8",
                                    "Pos1", "Pos2", "Pos3", "Pos4", "Pos5","Pos6 (Position Speed)",
                                    "Frame 1 (Top left)", "Frame 2 (Top left)", "Frame 3 (Bottom left)", "Frame 4 (Bottom left)", "Frame 5 (Top Right)", "Frame 6 (Top Right)", "Frame 7 (Bottom Right)", "Frame 8 (Bottom Right)",
                                    "Lime/UV", "Col5", "Col6", "Reserved"
                };

        int selected_Attribute = 0;

        SynchronizationContext context;

        bool[] buttons;
        float[] faders;
        bool[] encoderState;

        public int selectedPlayback = 0;

        public MainWindow()
        {
            InitializeComponent();

            buttons = new bool[256];
            faders = new float[256];
            encoderState = new bool[256];

            //String strHostName = Dns.GetHostName();
            //IPHostEntry iphostentry = Dns.GetHostEntry(strHostName);

            //foreach (IPAddress ipaddress in iphostentry.AddressList)
            //{
            //    if (ipaddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            //        ipInputMQ.Items.Add(ipaddress.ToString());

            //    if (ipaddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            //        ipInputTX.Items.Add(ipaddress.ToString());

            //}

            context = SynchronizationContext.Current;

            for (int i = 0; i < attributeNames.Length; i++)
            {
                attributes.Add(attributeNames[i], i);
            }

            AppResources = getAppResource();
            // if resources failed to load getAppResource returns null and
            // further dynamic access (AppResources.Network...) will throw
            if (AppResources == null)
            {
                // getAppResource already schedules a user message and Close(); stop initialization
                return;
            }
            // load MIDI-specific settings from resources
            LoadMidiSettingsFromResources();
            LoadLoggingSettingsFromResources();
            // load fixture definitions from resources (so Follow_Spot can construct FixtureType)
            LoadFixtureTypesFromResources();
            m_ResourceLoader_Thread = new Thread(new ThreadStart(resourceLoaderLoop))
            {
                IsBackground = true
            };
            m_ResourceLoader_Thread.Start();

            try
            {
                MQ_IPAddress = IPAddress.Parse((string)AppResources.Network.MAgicQIP);
                ARTNET_RXIPAddress = IPAddress.Parse((string)AppResources.Network.ArtNet.RXIP);
                ARTNET_RXSubNetMask = IPAddress.Parse((string)AppResources.Network.ArtNet.RXSubNetMask);
                ARTNET_TXIPAddress = IPAddress.Parse((string)AppResources.Network.ArtNet.TXIP);
                ARTNET_TXSubNetMask = IPAddress.Parse((string)AppResources.Network.ArtNet.TXSubNetMask);
                ARTNET_TXUseBroadcast = (bool)AppResources.Network.ArtNet.Broadcast;
                ARTNET_TXUniverse = (int)AppResources.Network.ArtNet.Universe;
            }


            catch (Exception e)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    MessageBox.Show("Cannot parse resource file\n" + e.Message, "Resource File Problem", MessageBoxButton.OK, MessageBoxImage.Stop);
                    //Close();
                }), DispatcherPriority.ApplicationIdle);
            }
        }

        IPAddress MQ_IPAddress = null;
        IPAddress ARTNET_RXIPAddress = null;
        IPAddress ARTNET_RXSubNetMask = null;
        IPAddress ARTNET_TXIPAddress = null;
        IPAddress ARTNET_TXSubNetMask = null;
        bool ARTNET_TXUseBroadcast = true;
        int ARTNET_TXUniverse = 0;

        public void saveAppResource()
        {
            // create a backup if the file exists
            if (System.IO.File.Exists(resourceFileName))
            {
                string res = System.IO.File.ReadAllText(resourceFileName);
                System.IO.File.WriteAllText(resourceFileName + ".bak", res);
            }

            // write formatted JSON for readability
            var formatted = Newtonsoft.Json.JsonConvert.SerializeObject(AppResources, Newtonsoft.Json.Formatting.Indented);
            System.IO.File.WriteAllText(resourceFileName, formatted);
            // notify connected clients that resources changed so they can refresh
            try { NotifyClientsConfigure(); } catch { }
        }



        public dynamic getAppResource()
        {
            try
            {
                var res = System.IO.File.ReadAllText(resourceFileName);
                return Newtonsoft.Json.JsonConvert.DeserializeObject(res);
            }
            catch (System.IO.FileNotFoundException)
            {
                MessageBox.Show("Cannot find resource file\n" + resourceFileName, "File Not Found", MessageBoxButton.OK, MessageBoxImage.Stop);    
                
                // schedule the error dialog and close to run after load completes
                Dispatcher.BeginInvoke(new Action(() =>
                {

                    Close();
                }), DispatcherPriority.ApplicationIdle);

                return null;
            }
        }

        public void LoadFixtureTypesFromResources()
        {
            try
            {
                FixtureCatalog.Clear();
                if (AppResources != null && AppResources.FixtureTypes != null)
                {
                    foreach (var token in AppResources.FixtureTypes)
                    {
                        try
                        {
                            var def = Newtonsoft.Json.JsonConvert.DeserializeObject<MidiApp.Common.FixtureTypeDefinition>(token.ToString());
                            if (!string.IsNullOrEmpty(def?.Name))
                                FixtureCatalog[def.Name] = def;
                        }
                        catch { }
                    }
                }
                // ensure at least one default exists
                if (FixtureCatalog.Count == 0)
                {
                var p = new MidiApp.Common.FixtureTypeDefinition
                    {
                        Name = "Pointe",
                        PanRange = 540.0,
                        TiltRange = 265.0,
                        PanInvert = false,
                        TiltInvert = false,
                        PanDMXBase = 1,
                        TiltDMXBase = 3,
                        ZoomDMXBase = 30,
                        IrisDMXBase = 0,
                        ZoomMin = 42.0,
                        ZoomMax = 3.0,
                        IrisMin = 0.0,
                        IrisMax = 0.0,
                        PanOffset = 0
                    };
                    FixtureCatalog[p.Name] = p;
                    PersistFixtureTypesToResources();
                }
            }
            catch { }
        }

        public void PersistFixtureTypesToResources()
        {
            try
            {
                var arr = new Newtonsoft.Json.Linq.JArray();
                foreach (var def in FixtureCatalog.Values)
                {
                    arr.Add(Newtonsoft.Json.Linq.JObject.FromObject(def));
                }
                if (AppResources == null) AppResources = new Newtonsoft.Json.Linq.JObject();
                AppResources.FixtureTypes = arr;
                saveAppResource();
            }
            catch { }
        }

        public static MidiApp.Common.FixtureTypeDefinition GetFixtureDefinitionOrDefault(string name)
        {
            if (string.IsNullOrEmpty(name)) return FixtureCatalog.Values.FirstOrDefault();
            if (FixtureCatalog.TryGetValue(name, out var def)) return def;
            return FixtureCatalog.Values.FirstOrDefault();
        }

        public static string[] GetAvailableFixtureTypes()
        {
            return FixtureCatalog.Keys.ToArray();
        }
        public void resourceLoaderLoop()
        {
            DateTime time = System.IO.File.GetLastWriteTime(resourceFileName);

            while (!IsAppExiting)
            {
                try
                {
                    DateTime latestTime = System.IO.File.GetLastWriteTime(resourceFileName);

                    if (latestTime > time)
                    {
                        AppResources = getAppResource();
                        time = latestTime;
                    }
                    else
                    {
                        Thread.Sleep(1000);
                    }
                }
                catch (ThreadInterruptedException)
                {

                }
            }
        }

        //public void LookForXTouch()
        //{
        //    XtouchSearcher.DoWorkWithModal(this, progress =>
        //    {

        //        while (inDevice == null)
        //        {
        //            if (inDevice == null)
        //            {
        //                progress.Report("Searching.");
        //                for (var d = 0; d < InputDevice.DeviceCount; d++)
        //                {
        //                    Console.WriteLine("Midi Input Device: " + InputDevice.GetDeviceCapabilities(d).name);

        //                    if (InputDevice.GetDeviceCapabilities(d).name.Contains(MIDI_DEVICE_NAME))
        //                    {
        //                        inDevice = new InputDevice(d);
        //                        break;
        //                    }
        //                }
        //                Thread.Sleep(500);
        //            }


        //            if (outDevice == null)
        //            {
        //                progress.Report("Searching..");
        //                for (var d = 0; d < OutputDevice.DeviceCount; d++)
        //                {
        //                    Console.WriteLine("Midi Output Device: " + OutputDevice.GetDeviceCapabilities(d).name);
        //                    if (OutputDevice.GetDeviceCapabilities(d).name.Contains(MIDI_DEVICE_NAME))
        //                    {
        //                        outDevice = new OutputDevice(d);
        //                        break;
        //                    }
        //                }
        //                Thread.Sleep(500);
        //            }
        //        }

        //    });
        //}

        Brush GreenFill = null;
        Brush RedFill = null;
        Brush OffFill = null;

        Stopwatch activityTimer = Stopwatch.StartNew();

        void MidiActivityMonitor()
        {

            while (true)
            {
                try
                {
                    Thread.Sleep(100);
                    context?.Post(delegate (object dummy)
                        {
                            if (activityTimer.ElapsedMilliseconds > 200)
                            {
                                if (inDevice != null)
                                {
                                    ActivityLED.Fill = OffFill;
                                }
                                else
                                {
                                    ActivityLED.Fill = RedFill;
                                }
                            }
                        }, null);
                }
                catch (ThreadInterruptedException)
                {

                }

            }
        }

        public void activity(int type)
        {
            activityTimer.Restart();
            context?.Post(delegate (object dummy)
                {
                    ActivityLED.Fill = GreenFill;
                }, null);
        }


        public static Color HSL2RGB(double h, double sl, double l)
        {

            double v;
            double r, g, b;

            h /= 360.0;
            sl /= 100.0;
            l /= 100.0;

            r = l;   // default to gray
            g = l;
            b = l;
            v = (l <= 0.5) ? (l * (1.0 + sl)) : (l + sl - l * sl);
            if (v > 0)
            {
                double m;
                double sv;
                int sextant;
                double fract, vsf, mid1, mid2;

                m = l + l - v;
                sv = (v - m) / v;
                h *= 6.0;
                sextant = (int)h;
                fract = h - sextant;
                vsf = v * sv * fract;
                mid1 = m + vsf;
                mid2 = v - vsf;
                switch (sextant)
                {
                    case 0:
                        r = v;
                        g = mid1;
                        b = m;
                        break;
                    case 1:
                        r = mid2;
                        g = v;
                        b = m;
                        break;
                    case 2:
                        r = m;
                        g = v;
                        b = mid1;
                        break;
                    case 3:
                        r = m;
                        g = mid2;
                        b = v;
                        break;
                    case 4:
                        r = mid1;
                        g = m;
                        b = v;
                        break;
                    case 5:
                        r = v;
                        g = m;
                        b = mid2;
                        break;
                }
            }
            Color rgb = new Color
            {
                A = 0xff,
                R = Convert.ToByte(r * 255.0f),
                G = Convert.ToByte(g * 255.0f),
                B = Convert.ToByte(b * 255.0f)
            };
            return rgb;
        }

        Stopwatch FSactivityTimer = Stopwatch.StartNew();

        double[] clientHues = { 0, 120, 240, 300, 60};

        SolidColorBrush[][] clientColours = new SolidColorBrush[5][];

        public ClientHandler[] clientHandlers = new ClientHandler[5];

        Button[] clientButtons = new Button[5];

        void FSActivityMonitor()
        {
            clientButtons[0] = Client0;
            clientButtons[1] = Client1;
            clientButtons[2] = Client2;
            clientButtons[3] = Client3;
            clientButtons[4] = Client4;

            context?.Post(delegate (object dummy)
                {

                    for (int i = 0; i < clientHues.Length; i++)
                    {
                        SolidColorBrush[] colors = new SolidColorBrush[3];

                        colors[0] = new SolidColorBrush(HSL2RGB(clientHues[i], 20.0, 25.0));
                        colors[1] = new SolidColorBrush(HSL2RGB(clientHues[i], 50.0, 35.0));
                        colors[2] = new SolidColorBrush(HSL2RGB(clientHues[i], 100.0, 50.0));

                        clientColours[i] = colors;

                    }
                }, null);

            while (true)
            {
                try
                {
                    Thread.Sleep(100);
                    context?.Post(delegate (object dummy)
                        {
                            if (FSactivityTimer.ElapsedMilliseconds > 200)
                            {
                                for (int i = 0; i < clientHues.Length; i++)
                                {
                                    if (clientHandlers[i] != null)
                                    {
                                        clientButtons[i].Background = clientColours[i][1];
                                    }
                                    else
                                    {
                                        clientButtons[i].Background = clientColours[i][0];
                                    }
                                }
                            }
                        }, null);
                }
                catch (ThreadInterruptedException)
                {

                }

            }
        }

        public void FSactivity(int clientID)
        {
            FSactivityTimer.Restart();
            context?.Post(delegate (object dummy)
                {
                    if (clientID>=0)
                        clientButtons[clientID].Background = clientColours[clientID][2];
                }, null);
        }


        Stopwatch ArtNetactivityTimer = Stopwatch.StartNew();

        void ArtNetActivityMonitor()
        {

            while (true)
            {
                try
                {
                    Thread.Sleep(100);
                    context?.Post(delegate (object dummy)
                        {
                            if (ArtNetactivityTimer.ElapsedMilliseconds > 200)
                            {
                                ArtNetActivityLED.Fill = OffFill;
                            }
                        }, null);
                }
                catch (ThreadInterruptedException)
                {

                }

            }
        }

        public void ArtNetactivity(int type)
        {
            ArtNetactivityTimer.Restart();
            context?.Post(delegate (object dummy)
                {
                    ArtNetActivityLED.Fill = GreenFill;
                }, null);
        }

        Stopwatch connectionTimer = Stopwatch.StartNew();
        void mqConnection_Monitor()
        {

            while (true)
            {
                try
                {
                    Thread.Sleep(500);
                    if ((receiver!=null) && (context != null))
                    {
                        context.Post(delegate (object dummy)
                        {
                            if (connectionTimer.ElapsedMilliseconds > 1000)
                            {
                                ConnectionLED.Fill = OffFill;
                            }
                        }, null);
                    }
                }
                catch (ThreadInterruptedException)
                {

                }

            }
        }

        public void activityMQ(int type)
        {
            connectionTimer.Restart();
            context?.Post(delegate (object dummy)
                {
                    ConnectionLED.Fill = GreenFill;
                }, null);
        }

        void ListenLoop()
        {
            bool justRecieved = false;

            // Capture token so we can observe cancellation requests
            var token = oscCancellationTokenSource?.Token ?? CancellationToken.None;

            while ((receiver != null) && !token.IsCancellationRequested)
            {
                try
                {
                    justRecieved = false;

                    if (outDevice != null)
                    {
                        OscPacket pkt = null;
                        try
                        {
                            // Use a short timeout receive if token cancellation is supported by the library
                            // otherwise rely on receiver.Dispose() to unblock Receive()
                            pkt = receiver.Receive();
                        }
                        catch (OperationCanceledException)
                        {
                            // cancellation requested, exit loop
                            break;
                        }
                        catch (Exception re)
                        {
                            // If cancellation requested, exit quietly
                            if (token.IsCancellationRequested)
                                break;

                            Log(re, "OSC Handler: Exception Thrown");
                            // continue so we keep listening
                            continue;
                        }
                        justRecieved = true;

                        LogDebug("OSC Packet: " + pkt.ToString());
                        activity(1);
                        activityMQ(1);

                        //  /exec/1/1, 0f
                        //  /exec/1/57, 0f
                        //  /pb/1, 0.796078f
                        //  /pb/1/flash, 1
                        //  /pb/3, 0f
                        //  /pb/3/flash, 0

                        OscMessage msg = OscMessage.Parse(pkt.ToString());

                        var parts = msg.Address.Split('/');

                        if (parts[1].Equals("exec"))
                        {
                            int page = Convert.ToInt32(parts[2]) - 1;
                            int execNum = Convert.ToInt32(parts[3]) - 1;
                            bool value = ((float)(msg[0]) > 0.5f);
                            int buttonId = 64 * page + execNum;

                            if ((buttonId>0) && (buttonId< buttons.Length) && (buttons[buttonId] != value))
                            {
                                buttons[buttonId] = value;

                                ChannelMessageBuilder builder = new ChannelMessageBuilder
                                {
                                    Command = ChannelCommand.NoteOn,
                                    Data1 = (execNum + 16),
                                    Data2 = buttons[buttonId] ? 1 : 0
                                };
                                builder.Build();
                                outDevice?.Send(builder.Result);
                                LogDebug("SetButton: " + (buttonId).ToString() + " " + buttons[buttonId]);
                            }

                        }
                        else if (parts[1].Equals("pb"))
                        {
                            int playback = Convert.ToInt32(parts[2]);
                            if (parts.Length > 3)
                            {
                                if (parts[3].Equals("flash"))
                                {

                                }
                            }
                            else
                            {
                                float value = ((float)(msg[0]));
                                if ((int)(127.0f * faders[playback]) != (int)(127.0f * value))
                                {
                                    faders[playback] = value;

                                    ChannelMessageBuilder builder = new ChannelMessageBuilder
                                    {
                                        Command = ChannelCommand.Controller,
                                        MidiChannel = 0
                                    };
                                    if (playback >= 10)
                                    {
                                        //for (var j = 0; j < 9; j++)
                                        //{
                                        //    builder.MidiChannel = 1;
                                        //    builder.Data1 = playback + j;
                                        //    builder.Data2 = (byte)(j*2);
                                        //    builder.Build();
                                        //    outDevice.Send(builder.Result);
                                        //    builder.MidiChannel = 0;
                                        //    builder.Data1 = playback+j;
                                        //    builder.Data2 = (byte)(value * 127.0f);
                                        //    builder.Build();
                                        //    outDevice.Send(builder.Result);
                                        //}
                                    }
                                    else
                                    {
                                        builder.Data1 = playback;
                                        builder.Data2 = (byte)(value * 127.0f);
                                        builder.Build();
                                        outDevice?.Send(builder.Result);
                                    }

                                    LogDebug("Set Fader: " + (playback).ToString() + " " + value);
                                }

                            }

                        }
                        // fspot/start/<FS1 spots list>:message+<FS22 spots list>$message@<viewID>
                        // fspot/start/202:Charlie%20SL%20Shelf
                        else if (parts[1].Equals("fspot"))
                        {
                            if (parts.Length >= 2)
                            {
                                if (parts[2] == "start")
                                {
                                    string ids = msg.ToString();
                                    int viewID = -1;
                                    ids = ids.Replace("\"", "");

                                    if (!ids.EndsWith("/"))
                                    {
                                        int viewpos = ids.LastIndexOf('@');
                                        if (viewpos > 0)
                                        {
                                            viewID = Int32.Parse(ids.Substring(viewpos + 1));
                                            ids = ids.Substring(0, viewpos);
                                        }
                                        else
                                        {
                                            viewpos = ids.Length;
                                        }

                                        ids = ids.Substring(ids.LastIndexOf('/') + 1);

                                        foreach (Follow_Spot spot in m_spots)
                                        {
                                            spot.MouseControlID = -1;
                                        }

                                        int mouse = 0;

                                        foreach (string s in ids.Split('+'))
                                        {
                                            string spots = s;
                                            string message = "";
                                            int message_Pos = spots.IndexOf(":");
                                            if (message_Pos != -1)
                                            {
                                                message = spots.Substring(message_Pos + 1);
                                                spots = spots.Substring(0, message_Pos);
                                            }

                                            foreach (string i in spots.Split(','))
                                            {
                                                string idspot = i;
                                                int zoom_Pos = idspot.IndexOf("z");
                                                if (zoom_Pos != -1)
                                                {
                                                    //message = idspot.Substring(zoom_Pos + 1);
                                                    idspot = idspot.Substring(0, zoom_Pos);
                                                }

                                                int headId = Int32.Parse(idspot);
                                                foreach (Follow_Spot spot in m_spots)
                                                {
                                                    if (spot.Head == headId)
                                                    {
                                                        spot.MouseControlID = mouse;
                                                    }
                                                }
                                            }
                                            SendClientMessage(mouse, message, spots, 3);
                                            LogDebug($"Followspot Message: Channel:{mouse}, {message}, {spots}");
                                            mouse++;
                                        }

                                    }

                                    //context.Post(delegate (object dummy)
                                    //{
                                    //    if (m_threeDWindow == null)
                                    //    {
                                    //        m_threeDWindow = new ThreeD();
                                    //        m_threeDWindow.grab();
                                    //    }
                                    //    else
                                    //    {
                                    //        m_threeDWindow.Show();
                                    //    }

                                    //    if (viewID > 0)
                                    //    {
                                    //        m_threeDWindow.setCameraView(viewID - 1);
                                    //    }

                                    //    if (spotsOnMouseControl())
                                    //    {
                                    //        m_threeDWindow.Macro_moveSpot(0);
                                    //        m_threeDWindow.setActive(true);
                                    //    }
                                    //    else
                                    //    {
                                    //        m_threeDWindow.setActive(false);
                                    //    }
                                    //}, null);

                                }
                                else if (parts[2] == "stop")
                                {
                                    foreach (Follow_Spot spot in m_spots)
                                    {
                                        spot.MouseControlID = -1;
                                    }

                                    SendClientMessage(0, "", "", 3);
                                    SendClientMessage(1, "", "", 3);
                                    SendClientMessage(2, "", "", 3);
                                    LogDebug($"Followspot Stop: Channel:0,1,2");

                                    //if (m_threeDWindow != null)
                                    //{
                                    //    context.Post(delegate (object dummy)
                                    //    {
                                    //        m_threeDWindow.setActive(false);
                                    //    }, null);
                                    //}
                                }
                                // fspot/message/message+message
                                // fspot/message
                                else if (parts[2] == "message")
                                {

                                    string ids = msg.ToString();
                                    ids = ids.Replace("\"", "");

                                    if (!ids.EndsWith("/"))
                                    {
                                        ids = ids.Substring(ids.LastIndexOf('/') + 1);
                                        if (parts.Length == 3)
                                        {
                                            ids = "";
                                        }
                                        int mouse = 0;

                                        foreach (string message in ids.Split('+'))
                                        {
                                            if (message != "$")
                                            {
                                                SendClientMessage(mouse, message, "0", 3);
                                                LogDebug($"Followspot Message: Channel:{mouse}, {message}, 0");
                                            }
                                        }
                                    }
                                }
                            }

                        }
                        else if (parts[1].Equals("sel"))
                        {
                            if (parts.Length >= 2)
                            {
                                if (Int32.TryParse(parts[2], out int selected_pb))
                                {
                                    ChannelMessageBuilder builder = new ChannelMessageBuilder();
                                    for (int j = 0; j < 9; j++)
                                    {
                                        buttons[j + 40 - 16] = false;
                                    }
                                    buttons[selected_pb +39 - 16] = true;
                                    selectedPlayback = selected_pb;
                                    LogDebug("selectedPlayback: " + selectedPlayback);
                                    builder.Command = ChannelCommand.NoteOn;
                                    for (int j = 0; j < 9; j++)
                                    {
                                        builder.Data1 = j + 40;
                                        builder.Data2 = buttons[j + 40 - 16] ? 2 : 0;
                                        builder.Build();
                                        outDevice?.Send(builder.Result);
                                    }
                                }
                            }
                        }

                    }
                }
                catch (System.Exception e)
                {
                    Log(e, "OSC Handler: Exception Thrown");
                }

                try
                {
                    if (!justRecieved)
                        Thread.Sleep(100);
                }
                catch (System.Threading.ThreadInterruptedException)
                {

                }
            }
        }

        public void SendClientMessage(int clientID, String message, String spots, int timeout)
        {
            MidiApp.Common.ClientMessage msg = new MidiApp.Common.ClientMessage
            {
                clientID = clientID,
                message = WebUtility.UrlDecode(message),
                spots = new int[spots.Split(',').Length]
            };
            msg.zooms = new int[msg.spots.Length];
            msg.HeightOffsets = new double[msg.spots.Length];
            msg.timeout = timeout;

            int p = 0;
            foreach (string s in spots.Split(','))
            {
                if (s.Length > 0)
                {
                    string idspot = s;
                    string num="";
                    int zoom_Pos = idspot.IndexOf("z");
                    int ho_Pos = 0;
                    if (zoom_Pos != -1)
                    {
                        num = idspot.Substring(zoom_Pos + 1);
                        ho_Pos = num.IndexOf("h");
                        if (ho_Pos != -1)
                        {
                            msg.HeightOffsets[p] = Double.Parse(num.Substring(ho_Pos + 1));

                            num = num.Substring(0, ho_Pos);
                        }
                        msg.zooms[p]= Int32.Parse(num);
                        idspot = idspot.Substring(0, zoom_Pos);
                    }

                    msg.spots[p++] = Int32.Parse(idspot);
                }
            }
            if (p == 0)
                msg.spots = null;

            try
            {
                var env = new MidiApp.Common.MessageEnvelope { Version = MidiApp.Common.Protocol.ProtocolVersion, Type = MidiApp.Common.MessageType.Message, Payload = msg };
                string json = Newtonsoft.Json.JsonConvert.SerializeObject(env);
                // ensure payload is valid UTF8 bytes
                byte[] payload = Encoding.UTF8.GetBytes(json);
                int len = payload.Length;
                byte[] buffer = new byte[len + 3];
                buffer[0] = (byte)MidiApp.Common.MessageType.Message;
                buffer[1] = (byte)(len / 256);
                buffer[2] = (byte)(len & 0xFF);
                Array.Copy(payload, 0, buffer, 3, len);

                if (clientID < clientHandlers.Length)
                {
                    ClientHandler ch = clientHandlers[clientID];
                    if (ch != null)
                    {
                        try
                        {
                            Socket client = ch.getClient();
                            if (client.Connected)
                                client.Send(buffer, len + 3, SocketFlags.None);
                        }
                        catch (Exception e)
                        {
                            ch.shutdown();
                            Log(e, $"Failed to send message to client {clientID}, shutting down connection");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log(ex, "SendClientMessage failed");
            }

        }

        public void Mover(object sender, System.Windows.Input.MouseEventArgs e)
        {
            Console.WriteLine("Mouse position" + e.GetPosition(this));
        }

        private void Window_Loaded(object source, RoutedEventArgs e)
        {

            context = SynchronizationContext.Current;

            //if (inDevice == null)
            //{
            //    LookForXTouch();

            //    if (inDevice == null)
            //    {
            //        Close();
            //        return;
            //    }
            //}

            attrName.Text = attributeNames[selected_Attribute];

            try
            {
                GreenFill = new RadialGradientBrush(Color.FromRgb(0x1D, 0xFF, 0x1D), Color.FromRgb(0x00, 0xB9, 0x00));
                RedFill = new RadialGradientBrush(Color.FromRgb(0xFF, 0x1D, 0x1D), Color.FromRgb(0xE0, 0x00, 0x00));
                OffFill = new RadialGradientBrush(Color.FromRgb(0x60, 0x80, 0x60), Color.FromRgb(0x20, 0x60, 0x20));

                // start MIDI devices
                StartMidi();

                foreach (dynamic v in AppResources.Lights)
                {
                    Follow_Spot spot = new Follow_Spot
                    {
                        Head = v.Head,
                        Universe = v.Universe,
                        Address = v.Address,
                        MouseControlID = -1
                    };
                    spot.setFixtureType((string)(v.Fixture.Value));

                    Point3D p;
                    switch ((int)v.Bar)
                    {
                        case 0: p = new Point3D((double)v.XOffset, 0.0, (double)AppResources.Bar0Height + 0.1); break;
                        case -1: p = new Point3D((double)v.XOffset, (double)AppResources.BarAudienceOffset, (double)AppResources.BarAudienceHeight + 0.1); break;
                        case 1: p = new Point3D((double)v.XOffset, (double)AppResources.Bar1Offset, (double)AppResources.Bar1Height + 0.1); break;
                        case 2: p = new Point3D((double)v.XOffset, (double)AppResources.Bar2Offset, (double)AppResources.Bar2Height + 0.1); break;
                        default: p = new Point3D((double)v.XOffset, (double)AppResources.Bar3Offset, (double)AppResources.Bar3Height + 0.1); break;
                    }
                    spot.Location = p;

                    m_spots.Add(spot);
                }
                FollowSpot_dataGrid.ItemsSource = m_spots;


                // initialize network using unified code path
                LoadNetworkSettingsFromResources();
                StartNetwork();

                if (FSactivity_Thread == null)
                {
                    FSactivity_Thread = new Thread(new ThreadStart(FSActivityMonitor))
                    {
                        IsBackground = true,
                        Name = "Follow Spot Activity Monitor"
                    };
                    FSactivity_Thread.Start();
                }

                if (activity_Thread == null)
                {
                    activity_Thread = new Thread(new ThreadStart(MidiActivityMonitor))
                    {
                        IsBackground = true,
                        Name = "Midi Activity Monitor"
                    };
                    activity_Thread.Start();
                }

                if (ArtNetactivity_Thread == null)
                {
                    ArtNetactivity_Thread = new Thread(new ThreadStart(ArtNetActivityMonitor))
                    {
                        IsBackground = true,
                        Name = "ArtNet Activity Monitor"
                    };
                    ArtNetactivity_Thread.Start();
                }

                if (mqConnection_Thread == null)
                {
                    mqConnection_Thread = new Thread(new ThreadStart(mqConnection_Monitor))
                    {
                        IsBackground = true,
                        Name = "MagicQ Activity Monitor"
                    };
                    mqConnection_Thread.Start();
                }

                ChannelMessageBuilder builder = new ChannelMessageBuilder
                {
                    Command = ChannelCommand.Controller,
                    Data1 = 127,
                    Data2 = 0
                };
                builder.Build();
                outDevice?.Send(builder.Result);



                builder.Command = ChannelCommand.ProgramChange;
                builder.MidiChannel = 1;
                builder.Data1 = 0;
                builder.Data2 = 0;
                builder.Build();
                outDevice?.Send(builder.Result);

                builder.Command = ChannelCommand.Controller;

                for (var i = 0; i < 127; i++)
                {
                    builder.Data1 = i;
                    builder.Data2 = 0;
                    builder.Build();
                    outDevice?.Send(builder.Result);
                }

                builder.Command = ChannelCommand.NoteOn;
                builder.Data1 = 0;
                builder.Data2 = 1;
                builder.Build();
                outDevice?.Send(builder.Result);

                for (var i = 0; i < 39; i++)
                {
                    builder.Data1 = i;
                    builder.Data2 = (i == 32) ? 2 : 0;
                    builder.Build();
                    outDevice?.Send(builder.Result);
                }

                selectedPlayback = 9;

                builder.Command = ChannelCommand.NoteOn;
                builder.Data1 = 38;
                builder.Data2 = 2;
                builder.Build();
                outDevice?.Send(builder.Result);
            }
            catch (Exception ex)
            {
                // use BeginInvoke so we don't close the window re-entrantly while loading
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    MessageBox.Show(ex.Message, "Error!",
                    MessageBoxButton.OK, MessageBoxImage.Stop);
                    Close();
                }), DispatcherPriority.ApplicationIdle);
            }

            // this.Topmost = true;
        }


        public static IEnumerable<(IPAddress Address, IPAddress NetMask)> GetAddressesFromInterfaceType(NetworkInterfaceType? interfaceType = null,
    Func<NetworkInterface, bool> predicate = null)
        {
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.SupportsMulticast && (!interfaceType.HasValue || adapter.NetworkInterfaceType == interfaceType) &&
                    adapter.OperationalStatus == OperationalStatus.Up)
                {
                    if (predicate != null)
                        if (!predicate(adapter))
                            continue;

                    IPInterfaceProperties ipProperties = adapter.GetIPProperties();

                    foreach (var ipAddress in ipProperties.UnicastAddresses)
                    {
                        if (ipAddress.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                            yield return (ipAddress.Address, ipAddress.IPv4Mask);
                    }
                }
            }
        }

        public bool spotsOnMouseControl()
        {
            int i = 0;
            for (i = 0; i < MainWindow.m_spots.Count; i++)
            {
                if (MainWindow.m_spots[i].MouseControlID >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        void ArtNet_NewPacket(object sender, NewPacketEventArgs<ArtNetPacket> e)
        {
            //Console.WriteLine($"Received ArtNet packet with OpCode: {e.Packet.OpCode} from {e.Source}");
            if (!spotsOnMouseControl())
            {
                ArtNetactivity(1);

                if (e.Packet.OpCode == Haukcode.ArtNet.ArtNetOpCodes.Dmx)
                {
                    ArtNetDmxPacket dmx = (ArtNetDmxPacket)e.Packet;
                    context.Post(delegate (object dummy)
                    {
                        foreach (Follow_Spot spot in m_spots)
                        {
                            if (dmx.Universe == spot.Universe -1)
                            {
                                try
                                {
                                    var def = GetFixtureDefinitionOrDefault(spot.FixtureTypeName) ?? new MidiApp.Common.FixtureTypeDefinition { PanRange = 540.0, TiltRange = 270.0, PanDMXBase = 1, TiltDMXBase = 3 };
                                    int panMsb = spot.Address + (def.PanDMXBase - 2);
                                    int panLsb = spot.Address + (def.PanDMXBase - 1);
                                    int tiltMsb = spot.Address + (def.TiltDMXBase - 2);
                                    int tiltLsb = spot.Address + (def.TiltDMXBase - 1);

                                    int panVal = 0, tiltVal = 0;
                                    if (panMsb >= 0 && panLsb >= 0 && panMsb < dmx.DmxData.Length && panLsb < dmx.DmxData.Length)
                                        panVal = (dmx.DmxData[panMsb] * 256) + dmx.DmxData[panLsb];
                                    if (tiltMsb >= 0 && tiltLsb >= 0 && tiltMsb < dmx.DmxData.Length && tiltLsb < dmx.DmxData.Length)
                                        tiltVal = (dmx.DmxData[tiltMsb] * 256) + dmx.DmxData[tiltLsb];

                                    double pan = Math.Round((panVal / 65535.0) * def.PanRange - (def.PanRange / 2.0), 3);
                                    double tilt = Math.Round((tiltVal / 65535.0) * def.TiltRange - (def.TiltRange / 2.0), 3);

                                    if (def.PanInvert) pan = -pan;
                                    if (def.TiltInvert) tilt = -tilt;

                                    spot.Pan = pan;
                                    spot.Tilt = tilt;
                                }
                                catch { }
                            }
                        }

                        //if (dmx.Universe == m_spots[0].Universe - 1)
                        //{
                        //                        Follow_Spot spot = m_spots[0];

                        //                        int p = (dmx.DmxData[spot.Address - 1] * 256) + dmx.DmxData[spot.Address];
                        //                        int t = (dmx.DmxData[spot.Address + 1] * 256) + dmx.DmxData[spot.Address + 2];

                        //Console.WriteLine("P: {0}, T:{1}", p, t);

                        //}



                        // Tell clients

                    }, null);

                    if ((spotsOnMouseControl()) && ((dmx.Universe != (short)ARTNET_TXUniverse)))
                    {
                        updateDMX(dmx.DmxData, (byte)(dmx.Universe - ARTNET_TXUniverse));
                    }
                }
            }

        }

        void informClients()
        {
            try
            {
                var states = new System.Collections.Generic.List<MidiApp.Common.SpotState>();
                foreach (var s in m_spots)
                {
                    states.Add(new MidiApp.Common.SpotState
                    {
                        Pan = s.Pan,
                        Tilt = s.Tilt,
                        Zoom = s.Zoom,
                        HeightOffset = s.HeightOffset,
                        TargetX = s.Target.X,
                        TargetY = s.Target.Y,
                        TargetZ = s.Target.Z,
                        MouseControlID = s.MouseControlID
                    });
                }

                var env = new MidiApp.Common.MessageEnvelope { Version = MidiApp.Common.Protocol.ProtocolVersion, Type = MidiApp.Common.MessageType.SpotUpdate, Payload = states };
                string json = Newtonsoft.Json.JsonConvert.SerializeObject(env);
                byte[] payload = Encoding.UTF8.GetBytes(json);
                int len = payload.Length;
                byte[] buffer = new byte[len + 3];
                buffer[0] = (byte)MidiApp.Common.MessageType.SpotUpdate;
                buffer[1] = (byte)(len / 256);
                buffer[2] = (byte)(len & 0xFF);
                Array.Copy(payload, 0, buffer, 3, len);

                for (int c = 0; c < clientHandlers.Length; c++)
                {
                    ClientHandler ch = clientHandlers[c];
                    if (ch != null)
                    {
                        try
                        {
                            Socket client = ch.getClient();
                            if (client.Connected)
                                client.Send(buffer, len + 3, SocketFlags.None);
                        }
                        catch (Exception)
                        {
                            ch.shutdown();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log(ex, "informClients failed");
            }
        }

        void ArtNetListner()
        {

            m_socket = new ArtNetSocket();
            m_TXsocket = new ArtNetSocket();

            m_socket.NewPacket += ArtNet_NewPacket;

            //var addresses = GetAddressesFromInterfaceType();
            //var addr = addresses.ToArray()[2];

            m_socket.Open(ARTNET_RXIPAddress, ARTNET_RXSubNetMask);

            //            addr = addresses.ToArray()[0];
            m_TXsocket.Open(ARTNET_TXIPAddress, ARTNET_TXSubNetMask);
            //            m_TXsocket.Open(addr.Address, addr.NetMask);
            m_TXsocket.EnableBroadcast = ARTNET_TXUseBroadcast;
        }

        // Selection changed handler to restart ArtNet listener when user picks a new interface
        private void ipInputTX_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                StopArtNetListener();

                object sel = (sender as ComboBox)?.SelectedItem;
                if (TryGetAddressPair(sel, out IPAddress addr, out IPAddress mask))
                {
                    ARTNET_RXIPAddress = addr;
                    ARTNET_RXSubNetMask = mask;
                }

                if (!StartArtNetListener())
                {
                    lblArtNetIp.ToolTip = "Failed to start ArtNet listener for this address";
                    borderArtNet.BorderBrush = Brushes.Red;
                    borderArtNet.BorderThickness = new Thickness(2);
                }
                else
                {
                    // restore default visuals from theme
                    lblArtNetIp.ClearValue(FrameworkElement.ToolTipProperty);
                    borderArtNet.ClearValue(Control.BorderBrushProperty);
                    borderArtNet.ClearValue(Control.BorderThicknessProperty);

                    // persist the successful selection to resources.json
                    try
                    {
                        UpdateResourceNetworkAddresses(mqIp: null, artnetRxIp: ARTNET_RXIPAddress, artnetRxMask: ARTNET_RXSubNetMask);
                    }
                    catch { }
                }
            }
            catch (Exception)
            {
                // swallow selection handler exceptions
            }
        }

        /// <summary>
        /// Update network entries in the resources.json and save the file.
        /// Pass null for any value you don't want to change.
        /// </summary>
        public bool UpdateResourceNetworkAddresses(IPAddress mqIp = null,
                                                  IPAddress artnetRxIp = null,
                                                  IPAddress artnetRxMask = null,
                                                  IPAddress artnetTxIp = null,
                                                  IPAddress artnetTxMask = null,
                                                  bool? txBroadcast = null,
                                                  int? txUniverse = null)
        {
            try
            {
                // ensure structure exists
                if (AppResources == null)
                {
                    AppResources = new Newtonsoft.Json.Linq.JObject();
                }

                if (AppResources.Network == null)
                {
                    AppResources.Network = new Newtonsoft.Json.Linq.JObject();
                }

                if (AppResources.Network.ArtNet == null)
                {
                    AppResources.Network.ArtNet = new Newtonsoft.Json.Linq.JObject();
                }

                if (mqIp != null)
                    AppResources.Network.MAgicQIP = mqIp.ToString();

                if (artnetRxIp != null)
                    AppResources.Network.ArtNet.RXIP = artnetRxIp.ToString();

                if (artnetRxMask != null)
                    AppResources.Network.ArtNet.RXSubNetMask = artnetRxMask.ToString();

                if (artnetTxIp != null)
                    AppResources.Network.ArtNet.TXIP = artnetTxIp.ToString();

                if (artnetTxMask != null)
                    AppResources.Network.ArtNet.TXSubNetMask = artnetTxMask.ToString();

                if (txBroadcast.HasValue)
                    AppResources.Network.ArtNet.Broadcast = txBroadcast.Value;

                if (txUniverse.HasValue)
                    AppResources.Network.ArtNet.Universe = txUniverse.Value;

                // write to disk (creates .bak via saveAppResource)
                saveAppResource();
                return true;
            }
            catch (Exception ex)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    MessageBox.Show("Failed to update resource file:\n" + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }));
                return false;
            }
        }

        private bool TryGetAddressPair(object obj, out IPAddress address, out IPAddress netMask)
        {
            address = null;
            netMask = null;
            if (obj == null)
                return false;

            // common case: ValueTuple<IPAddress, IPAddress>
            if (obj is ValueTuple<IPAddress, IPAddress> vt)
            {
                address = vt.Item1;
                netMask = vt.Item2;
                return true;
            }

            var t = obj.GetType();
            var pAddress = t.GetProperty("Address");
            var pNet = t.GetProperty("NetMask");
            if (pAddress != null && pNet != null)
            {
                address = pAddress.GetValue(obj) as IPAddress;
                netMask = pNet.GetValue(obj) as IPAddress;
                return address != null && netMask != null;
            }

            var p1 = t.GetProperty("Item1");
            var p2 = t.GetProperty("Item2");
            if (p1 != null && p2 != null)
            {
                address = p1.GetValue(obj) as IPAddress;
                netMask = p2.GetValue(obj) as IPAddress;
                return address != null && netMask != null;
            }

            return false;
        }

        private bool StartArtNetListener()
        {
            try
            {
                StopArtNetListener();
                ArtNetListner();
                //ipInputTX.ClearValue(FrameworkElement.StyleProperty);
                return true;
            }
            catch (Exception)
            {
                StopArtNetListener();
                return false;
            }
        }

        private void StopArtNetListener()
        {
            try
            {
                if (m_socket != null)
                {
                    try { m_socket.NewPacket -= ArtNet_NewPacket; } catch { }
                    try { m_socket.Close(); } catch { }
                    try { m_socket.Dispose(); } catch { }
                    m_socket = null;
                }

                if (m_TXsocket != null)
                {
                    try { m_TXsocket.Close(); } catch { }
                    try { m_TXsocket.Dispose(); } catch { }
                    m_TXsocket = null;
                }
            }
            catch { }
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            inDevice?.Close();

            outDevice?.Close();
            receiver?.Close();
            receiver = null;

            OSC_ListenerThread?.Interrupt();

            // signal background loops to stop
            IsAppExiting = true;

            // stop resource loader thread
            try { m_ResourceLoader_Thread?.Interrupt(); } catch { }

            // stop other background threads
            try { activity_Thread?.Interrupt(); } catch { }
            try { FSactivity_Thread?.Interrupt(); } catch { }
            try { ArtNetactivity_Thread?.Interrupt(); } catch { }
            try { mqConnection_Thread?.Interrupt(); } catch { }

            // attempt graceful shutdown
            try { StopNetwork(); } catch { }
            try { inDevice?.Close(); } catch { }
            try { outDevice?.Close(); } catch { }

            // Ensure application exits
            try { Application.Current.Shutdown(); } catch { Environment.Exit(0); }

        }

        private void inDevice_Error(object source, ErrorEventArgs e)
        {
            Dispatcher.Invoke(() =>
            { MessageBox.Show(e.Error.Message, "Error!", MessageBoxButton.OK, MessageBoxImage.Stop); }, DispatcherPriority.ApplicationIdle);
        }

        private void HandleChannelMessageReceived(object source, ChannelMessageEventArgs e)
        {

            activity(0);
            LogDebug("Channel Message: " + e.Message.Command.ToString() + ", " + e.Message.Data1 + ", " + e.Message.Data2);
            if ((e.Message.Command == ChannelCommand.Controller) && (e.Message.Data1 < 10))
            {
                sender.Send(new OscMessage("/pb/" + e.Message.Data1, e.Message.Data2 / 127.0f));
                faders[e.Message.Data1] = e.Message.Data2 / 127.0f;
            }
            else if ((e.Message.Command == ChannelCommand.Controller) && (e.Message.Data1 >= 10))
            {
                int attribute = (e.Message.Data1 - 10);
                int delta = e.Message.Data2;

                if (e.Message.Data1 == 25)
                {
                    attribute = selected_Attribute;
                }

                if (e.Message.Data1 == 24)
                {
                    delta = (e.Message.Data2 < 64) ? 1 : -1;

                    selected_Attribute = (selected_Attribute + delta) % (attributeNames.Length);

                    if (selected_Attribute < 0)
                        selected_Attribute += attributeNames.Length;

                    sender.Send(new OscMessage("/pb/10/" + (selected_Attribute + 1), 1.00f));

                    context.Post(delegate (object dummy)
                    {
                        attrName.Text = attributeNames[selected_Attribute];
                    }, null);

                }
                else if (e.Message.Data2 < 64)
                {
                    if (encoderState[e.Message.Data1 - 10])
                    {
                        delta *= 2;
                    }

                    sender.Send(new OscMessage("/rpc", "\\07," + (attribute) + "," + (delta) + "H"));
                    LogDebug("OSC Send: " + "/rpc " + "\\07, " + (attribute) + ", " + (delta) + "," + ((encoderState[e.Message.Data1 - 10]) ? "1" : "0") + "H");
                }
                else
                {
                    delta = e.Message.Data2 - 64;
                    if (encoderState[e.Message.Data1 - 10])
                    {
                        delta *= 2;
                    }
                    sender.Send(new OscMessage("/rpc", "\\08," + (attribute) + "," + (delta) + "H"));
                    LogDebug("OSC Send: " +"/rpc " + "\\08, " + (attribute) + ", " + (delta) + "," +((encoderState[e.Message.Data1 - 10]) ?"1":"0")+ "H");
                }

                //Console.WriteLine("Controller: " + e.Message.Data1 + ":" + e.Message.Data2);

            }
            else if ((e.Message.Command == ChannelCommand.NoteOn) && (e.Message.Data1 < 16) && (e.Message.Data2 == 127))
            {
                encoderState[e.Message.Data1] = !encoderState[e.Message.Data1];
                ChannelMessageBuilder builder = new ChannelMessageBuilder();
                int encoderId = e.Message.Data1 + 10;

                builder.Command = ChannelCommand.Controller;
                builder.MidiChannel = 1;
                builder.Data1 = encoderId;
                builder.Data2 = encoderState[e.Message.Data1] ? 0 : 4;
                builder.Build();
                outDevice?.Send(builder.Result);
                builder.MidiChannel = 0;
                builder.Data1 = encoderId;
                builder.Data2 = encoderState[e.Message.Data1] ? 0 : 64;
                builder.Build();
                outDevice?.Send(builder.Result);
            }
            else if ((e.Message.Command == ChannelCommand.NoteOn) && (e.Message.Data1 >= 16) && (e.Message.Data1 <= 39) && (e.Message.Data2 == 127))
            {
                ChannelMessageBuilder builder = new ChannelMessageBuilder();
                buttons[e.Message.Data1 - 16] = !buttons[e.Message.Data1 - 16];

                sender.Send(new OscMessage("/exec/" + (e.Message.Data1 - 15), buttons[e.Message.Data1 - 16] ? 1 : 0));
                LogDebug("OSC Send: /exec/" + (e.Message.Data1 - 15).ToString() + buttons[e.Message.Data1-16]);
            }
            else if ((e.Message.Command == ChannelCommand.NoteOff) && (e.Message.Data1 >= 16) && (e.Message.Data1 <= 39) && (e.Message.Data2 == 0))
            {
                ChannelMessageBuilder builder = new ChannelMessageBuilder
                {
                    Command = ChannelCommand.NoteOn,
                    Data1 = (e.Message.Data1),
                    Data2 = buttons[e.Message.Data1 - 16] ? 1 : 0
                };
                builder.Build();
                outDevice?.Send(builder.Result);
                LogDebug("OSC SetButton: " + e.Message.Data1.ToString() + " " + buttons[e.Message.Data1]);
                //                sender.Send(new OscMessage("/feedback/exec"));
            }
            else if ((e.Message.Command == ChannelCommand.NoteOn) && (e.Message.Data1 >= 40) && (e.Message.Data1 <= 48) && (e.Message.Data2 >= 50))
            {
                ChannelMessageBuilder builder = new ChannelMessageBuilder();
                for (int j = 0; j < 9; j++)
                {
                    buttons[j + 40 - 16] = false;
                }
                buttons[e.Message.Data1 - 16] = true;
                selectedPlayback = e.Message.Data1 - 39;
                LogDebug("OSC selectedPlayback: " + selectedPlayback);
                builder.Command = ChannelCommand.NoteOn;
                for (int j = 0; j < 9; j++)
                {
                    builder.Data1 = j + 40;
                    builder.Data2 = buttons[j + 40 - 16] ? 2 : 0;
                    builder.Build();
                    outDevice?.Send(builder.Result);
                }
            }
            else if ((e.Message.Command == ChannelCommand.NoteOff) && (e.Message.Data1 >= 40) && (e.Message.Data1 <= 48) && (e.Message.Data2 == 0))
            {
                ChannelMessageBuilder builder = new ChannelMessageBuilder
                {
                    Command = ChannelCommand.NoteOn
                };
                for (int j = 0; j < 9; j++)
                {
                    builder.Data1 = j + 40;
                    builder.Data2 = buttons[j + 40 - 16] ? 2 : 0;
                    builder.Build();
                    outDevice?.Send(builder.Result);
                }
                LogDebug("OSC SetButton: " + e.Message.Data1.ToString() + " " + buttons[e.Message.Data1]);
            }
            else if ((e.Message.Command == ChannelCommand.NoteOn) && (e.Message.Data1 >= 49) && (e.Message.Data1 <= 54) && (e.Message.Data2 >= 50))
            {
                if (selectedPlayback > 0)
                {
                    switch (e.Message.Data1)
                    {
                        case 49:
                            sender.Send(new OscMessage("/rpc", selectedPlayback + "B"));
                            break;
                        case 50:
                            sender.Send(new OscMessage("/rpc", selectedPlayback + "F"));
                            break;
                        case 51:
                            sender.Send(new OscMessage("/rpc", "\\31H"));
                            break;
                        case 52:
                            sender.Send(new OscMessage("/rpc", "\\30H"));
                            break;
                        case 53:
                            sender.Send(new OscMessage("/rpc", selectedPlayback + "S"));
                            sender.Send(new OscMessage("/rpc", selectedPlayback + "R"));
                            break;
                        case 54:
                            sender.Send(new OscMessage("/rpc", selectedPlayback + "G"));
                            break;
                    }
                }
                LogDebug("OSC SetButton: " + e.Message.Data1.ToString() + " " + buttons[e.Message.Data1]);
            }
            else if ((e.Message.Command == ChannelCommand.NoteOff) && (e.Message.Data1 == 54))
            {
                ChannelMessageBuilder b2 = new ChannelMessageBuilder
                {
                    Command = ChannelCommand.NoteOn,
                    MidiChannel = 1,

                    Data1 = 38,
                    Data2 = 2
                };
                b2.Build();
                outDevice?.Send(b2.Result);
            }

        }


        private void HandleSysExMessageReceived(object source, SysExMessageEventArgs e)
        {
            context.Post(delegate (object dummy)
            {
                string result = "\n\n"; ;

                foreach (byte b in e.Message)
                {
                    result += string.Format("{0:X2} ", b);
                }
                LogDebug($"SysEx Message Received: {result}");
                //                sysExRichTextBox.AppendText(result);
            }, null);
        }

        private void HandleSysCommonMessageReceived(object source, SysCommonMessageEventArgs e)
        {
        }


        Stopwatch FWatch = Stopwatch.StartNew();
        double FLastMillis;
        double FDiff;
        double FDiffTimeStamp;
        int counter;
        int FLastTimestamp;

        private void HandleSysRealtimeMessageReceived(object source, SysRealtimeMessageEventArgs e)
        {
            counter++;
            if (counter % 24 == 0)
            {
                var millis = FWatch.Elapsed.TotalMilliseconds;
                FDiff = 60000 / (millis - FLastMillis);
                FLastMillis = millis;

                var timestamp = e.Message.Timestamp;
                FDiffTimeStamp = 60000.0 / (timestamp - FLastTimestamp);
                FLastTimestamp = timestamp;
            }
        }



        private void AdonisWindow_PreviewLostKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
        {
            var window = (Window)sender;
            window.Topmost = (bool)alwaysOnTop.IsChecked;
        }

        private void alwaysOnTop_Unchecked(object sender, RoutedEventArgs e)
        {
            AdonisWindow_PreviewLostKeyboardFocus(this, null);
        }

        private void alwaysOnTop_Checked(object sender, RoutedEventArgs e)
        {
            AdonisWindow_PreviewLostKeyboardFocus(this, null);
        }

        private byte ArtNetSequence = 0;
        public void PointSpots()
        {
            //foreach (Follow_Spot spot in m_spots)
            //{
            //    Vector3D p = (spot.Target - spot.Location);
            //    Point3D direction = Spherical.ToSpherical(-p.Y, p.X, p.Z);
            //    direction.Y += 90;

            //    direction = Spherical.MinSphericalMove(new Point3D(1, spot.Tilt, spot.Pan), direction);
            //    spot.Tilt = direction.Y;
            //    spot.Pan = direction.Z;
            //}

            updateDMX();
        }

        public void updateDMX(byte[] packet, byte universe)
        {
            ArtNetSequence++;

            if (m_TXsocket.EnableBroadcast)
            {
                m_TXsocket.Send(new ArtNetDmxPacket
                {
                    Sequence = ArtNetSequence,
                    Physical = 1,
                    Universe = (short)(ARTNET_TXUniverse+ universe-1),
                    DmxData = packet
                });
            }
            else
            {
                RdmEndPoint address = new RdmEndPoint(ARTNET_TXIPAddress);
                m_TXsocket.Send(new ArtNetDmxPacket
                {
                    Sequence = ArtNetSequence,
                    Physical = 1,
                    Universe = (short)(ARTNET_TXUniverse + universe - 1),
                    DmxData = packet
                }, address);
            }
            ArtNetactivity(2);
        }

        public void updateDMX()
        {
            HashSet<int> universes = new HashSet<int>();

            foreach (Follow_Spot spot in m_spots)
            {
                universes.Add(spot.Universe);
            }

            foreach (byte universe in universes)
            {
                byte[] packet = new byte[512];

                foreach (Follow_Spot spot in m_spots)
                {
                    if (universe == spot.Universe)
                    {
                        try
                        {
                            var def = GetFixtureDefinitionOrDefault(spot.FixtureTypeName) ?? new MidiApp.Common.FixtureTypeDefinition { PanRange = 540.0, TiltRange = 270.0, PanDMXBase = 1, TiltDMXBase = 3, ZoomDMXBase = 30 };
                            double pan = spot.Pan;
                            double tilt = spot.Tilt;
                            if (def.PanInvert) pan = -pan;
                            if (def.TiltInvert) tilt = -tilt;

                            int PanDMX = (int)Math.Round((((pan + (def.PanRange / 2)) / def.PanRange) * 65535.0), 0);
                            int TiltDMX = (int)Math.Round((((tilt + (def.TiltRange / 2)) / def.TiltRange) * 65535.0), 0);

                            packet[spot.Address + (def.PanDMXBase - 2)] = (byte)(PanDMX / 256);
                            packet[spot.Address + (def.PanDMXBase - 1)] = (byte)(PanDMX % 256);
                            packet[spot.Address + (def.TiltDMXBase - 2)] = (byte)(TiltDMX / 256);
                            packet[spot.Address + (def.TiltDMXBase - 1)] = (byte)(TiltDMX % 256);
                            packet[spot.Address + (def.ZoomDMXBase - 2)] = (byte)(spot.Zoom);
                        }
                        catch { }
                    }
                }

                updateDMX(packet, universe);
            }
        }

        // Thread signal.  
        public static ManualResetEvent allDone = new ManualResetEvent(false);
        Thread listenThread;
        Socket listener;

        public void StartListening(IPAddress ipAddress)
        {
            // Establish the local endpoint for the socket.  
            // The DNS name of the computer  
            // running the listener is "host.contoso.com".  
            //            IPHostEntry ipHostInfo = Dns.GetHostEntry(Dns.GetHostName());
            //            IPAddress ipAddress = MQ_IPAddress;
            IPEndPoint localEndPoint = new IPEndPoint(IPAddress.Any, 11000);

            // Create a TCP/IP socket.  
            listener = new Socket(ipAddress.AddressFamily,
                SocketType.Stream, ProtocolType.Tcp);

            // Bind the socket to the local endpoint and listen for incoming connections.  
            try
            {
                listener.Bind(localEndPoint);
                listener.Listen(100);

                if (listenThread == null)
                {
                    listenThread = new Thread(new ThreadStart(listenLoop))
                    {
                        IsBackground = true
                    };
                    listenThread.Start();
                }

            }
            catch (Exception e)
            {
                Log(e, "Cannot open FollowSpot Client port for listening");
            }
        }

        public void listenLoop()
        {
            try
            {
                while (true)
                {
                    // Set the event to nonsignaled state.  
                    allDone.Reset();

                    // Start an asynchronous socket to listen for connections.  
                    LogDebug("Waiting for a followspot client connection...");
                    Socket client = listener.Accept();
                    Console.WriteLine("Followspot client: Connected ...");
                    ClientHandler ch = new ClientHandler(client, this);

                    ch.start();
                }
            }
            catch (Exception e)
            {
                Log(e, "Exception when listening for Fspot clients");
            }
        }

        private void button_reconnectMQ_Click(object sender, RoutedEventArgs e)
        {
            setupMQListener();
        }

        private void button_reconnectMIDI_Click(object sender, RoutedEventArgs e)
        {
            RestartMidi();
        }

        private void btnAddFSpot_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Create new spot with sensible defaults
                Follow_Spot spot = new Follow_Spot
                {
                    MouseControlID = -1
                };

                // assign next available head id
                int nextHead = 1;
                if (m_spots.Count > 0)
                    nextHead = m_spots.Max(s => s.Head) + 1;
                spot.Head = nextHead;

                spot.Universe = 0;
                spot.Address = 1;
                spot.Bar = 0;
                spot.setFixtureType("Pointe");

                // set a default location; try to use AppResources bar height if available
                double z = 0.1;
                try { z = (double)AppResources.Bar0Height + 0.1; } catch { }
                spot.Location = new Point3D(0.0, 0.0, z);

                m_spots.Add(spot);

                // persist and refresh UI
                PersistSpotsToResources();
                FollowSpot_dataGrid.Items.Refresh();
                FollowSpot_dataGrid.SelectedItem = spot;
                FollowSpot_dataGrid.ScrollIntoView(spot);

                // update outgoing DMX so the new spot has initial values
                updateDMX();
            }
            catch (Exception ex)
            {
                Log(ex, "Failed to add follow spot");
            }
        }

        //    private void btnAddFSpotType_Click(object sender, RoutedEventArgs e)
        //    {
        //        try
        //        {
        //            var dlg = new FixtureTypeManager();
        //            dlg.Owner = this;
        //            if (dlg.ShowDialog() == true)
        //            {
        //                // reload catalog
        //                LoadFixtureTypesFromResources();
        //                FollowSpot_dataGrid.Items.Refresh();
        //            }
        //        }
        //        catch (Exception ex)
        //        {
        //            Log(ex, "Failed to open Fixture Type Manager");
        //        }

        //    }
    }


    public class ClientHandler
    {
        Socket client;
        MainWindow mainWindow;
        Thread clientThread;
        int clientID = -1;

        public Socket getClient()
        {
            return client;
        }

        public ClientHandler(Socket p_client, MainWindow p_mainWindow)
        {
            client = p_client;
            mainWindow = p_mainWindow;

            try
            {
                if (clientThread == null)
                {
                    clientThread = new Thread(new ThreadStart(clientLoop))
                    {
                        IsBackground = true
                    };
                }
            }
            catch (Exception e)
            {
                mainWindow?.Log(e, "Exception when listening for starting client");
            }

        }

        public void start()
        {
            clientThread.Start();
        }

        public void shutdown()
        {
            try
            {
                mainWindow?.Log($"Client {clientID} shutting down.");
                if (clientID >= 0)
                    mainWindow.clientHandlers[clientID] = null;

                client.Shutdown(SocketShutdown.Both);
                client.Close();
                mainWindow?.Log($"Client {clientID} shut down.");
            }
            catch (Exception w)
            {
                mainWindow?.Log(w, $"Client {clientID} shut down error");
            }
        }

        void clientLoop()
        {
            byte[] buffer = new byte[1024];

            try
            {
                // Connect to the remote endpoint.  
                while (true)
                {
                    int count = client.Receive(buffer, 1, SocketFlags.None);
                    mainWindow.FSactivity(clientID);

                    switch ((MidiApp.Common.MessageType)buffer[0])
                    {
                        case MidiApp.Common.MessageType.Initialize:
                            mainWindow?.LogDebug("Server Command: " + buffer[0]);
                            break;
                        case MidiApp.Common.MessageType.ConfigureClient:
                            {
                                client.Receive(buffer, 1, 1, SocketFlags.None);
                                clientID = buffer[1] - 1;
                                if (clientID == -1)
                                {
                                    for (int i = 0; i < mainWindow.clientHandlers.Length; i++)
                                    {
                                        if (mainWindow.clientHandlers[i] == null)
                                        {
                                            clientID = i;
                                            break;
                                        }
                                    }
                                }

                                if (clientID == mainWindow.clientHandlers.Length || clientID==-1)
                                {
                                    client.Shutdown(SocketShutdown.Both);
                                    client.Close();
                                    return;
                                }

                                mainWindow.clientHandlers[clientID]?.shutdown();
                                mainWindow.clientHandlers[clientID] = this;

                                mainWindow?.LogDebug("Server Command: " + buffer[0]);
                                // Wrap config in envelope for versioning
                                var configEnv = new MidiApp.Common.MessageEnvelope { Version = MidiApp.Common.Protocol.ProtocolVersion, Type = MidiApp.Common.MessageType.ConfigureClient, Payload = mainWindow.getAppResource() };
                                string json = Newtonsoft.Json.JsonConvert.SerializeObject(configEnv);
                                byte[] resourceBytes = Encoding.UTF8.GetBytes(json);
                                int length = resourceBytes.Length;
                                byte[] op_buffer = new byte[length + 4];
                                op_buffer[0] = 1; // Server Update
                                op_buffer[1] = (byte)(length / 256);
                                op_buffer[2] = (byte)(length & 0xFF);
                                op_buffer[3] = (byte)clientID;

                                Array.Copy(resourceBytes, 0, op_buffer, 4, length);
                                try
                                {
                                    if (client.Connected)
                                        client.Send(op_buffer, length + 4, SocketFlags.None);
                                }
                                catch (Exception)
                                {
                                    shutdown();
                                }
                            }
                            break;

                        case MidiApp.Common.MessageType.SpotUpdate:
                            {

                                client.Receive(buffer, 1, 2, SocketFlags.None);
                                int res_length = buffer[1] * 256 + buffer[2];
                                byte[] rcv_buffer = new byte[res_length];
                                int recieved = 0;
                                while (recieved < res_length)
                                {
                                    recieved += client.Receive(rcv_buffer, recieved, res_length - recieved, SocketFlags.None);
                                }

                                // parse JSON spot update
                                try
                                {
                                    string json = Encoding.UTF8.GetString(rcv_buffer);
                                    var env = Newtonsoft.Json.JsonConvert.DeserializeObject<MidiApp.Common.MessageEnvelope>(json);
                                    if (env != null && env.Type == MidiApp.Common.MessageType.SpotUpdate)
                                    {
                                        var arr = ((Newtonsoft.Json.Linq.JArray)env.Payload).ToObject<System.Collections.Generic.List<MidiApp.Common.SpotState>>();
                                        for (int i = 0; i < MainWindow.m_spots.Count && i < arr.Count; i++)
                                        {
                                            if (MainWindow.m_spots[i].MouseControlID == clientID)
                                            {
                                                var s = arr[i];
                                                MainWindow.m_spots[i].Pan = s.Pan;
                                                MainWindow.m_spots[i].Tilt = s.Tilt;
                                                MainWindow.m_spots[i].Zoom = s.Zoom;
                                                MainWindow.m_spots[i].HeightOffset = s.HeightOffset;
                                                MainWindow.m_spots[i].Target = new System.Windows.Media.Media3D.Point3D(s.TargetX, s.TargetY, s.TargetZ);
                                            }
                                        }

                                        mainWindow.updateDMX();
                                    }
                                }
                                catch (Exception ex)
                                {
                                    Console.WriteLine("Failed to parse SpotUpdate JSON: " + ex.Message);
                                }

                            }
                            break;
                        case MidiApp.Common.MessageType.Message:
                            {
                                client.Receive(buffer, 1, 2, SocketFlags.None);
                                int res_length = buffer[1] * 256 + buffer[2];
                                byte[] rcv_buffer = new byte[res_length];
                                int recieved = 0;
                                while (recieved < res_length)
                                {
                                    recieved += client.Receive(rcv_buffer, recieved, res_length - recieved, SocketFlags.None);
                                }

                                try
                                {
                                    string json = Encoding.UTF8.GetString(rcv_buffer);
                                    var env = Newtonsoft.Json.JsonConvert.DeserializeObject<MidiApp.Common.MessageEnvelope>(json);
                                    if (env != null && env.Type == MidiApp.Common.MessageType.Message)
                                    {
                                        var msg = ((Newtonsoft.Json.Linq.JObject)env.Payload).ToObject<MidiApp.Common.ClientMessage>();
                                        // message handling
                                    }
                                }
                                catch (Exception ex)
                                {
                                    Console.WriteLine("Failed to parse Message JSON: " + ex.Message);
                                }
                            }
                            break;

                        default:
                            Console.WriteLine("Server Command: " + buffer[0]);
                            break;
                    }

                }
            }
            catch (Exception e)
            {
                Console.WriteLine("Exception in clientLoop: " + e);

                shutdown();
            }

        }
    }
}

// duplicate legacy types removed - use MidiApp.Common types

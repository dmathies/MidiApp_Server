using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media.Media3D;

namespace MidiApp
{
    [Serializable()]
    public class Follow_Spot : INotifyPropertyChanged
    {
        private double pan;
        private double tilt;

        // keep a simple name of the fixture type for persistence and UI
        private string fixtureTypeName = "Pointe";

        [field: NonSerialized()]
        private int mouseControlID = -1;

        private int zoom = 128;  // Megapointe mode 2: Channel 30

        private double heightOffset = 0.0;
        private double panOffset = 0.0;

        private Point3D target;
        private Point3D currentTarget;

        [field: NonSerialized()]
        public event PropertyChangedEventHandler PropertyChanged;

        public Point3D Location { get; set; }
        public int Head { get; set; }
        public int Universe { get; set; }
        public int Address { get; set; }
        public int Bar { get; set; }
        public Vector3D Velocity { get; set; }
        public Vector3D Acceleration { get; set; }

        public string DMX_Base
        {
            get => Universe.ToString() + "-" + Address.ToString();
        }

        public Point3D Target { get => target; set { target = value; OnPropertyChanged(); } }
        public Point3D CurrentTarget { get => currentTarget; set { currentTarget = value; OnPropertyChanged(); } }
        public double Pan { get => pan; set { pan = value; OnPropertyChanged(); } }
        public double Tilt { get => tilt; set { tilt = value; OnPropertyChanged(); } }
        public int MouseControlID { get => mouseControlID; set { mouseControlID = value; OnPropertyChanged(); } }
        public int Zoom { get => zoom; set { zoom = value; OnPropertyChanged(); } }
        public double HeightOffset { get => heightOffset; set { heightOffset = value; OnPropertyChanged(); } }
        public double PanOffset { get => panOffset; set { panOffset = value; OnPropertyChanged(); } }

        public string FixtureTypeName { get => fixtureTypeName; }

        // compatibility property used by existing server code
        public FixtureType FixtureType { get => new FixtureType(fixtureTypeName); }

        public void setFixtureType(string type)
        {
            fixtureTypeName = type;
            OnPropertyChanged(nameof(FixtureTypeName));
        }

        public static string[] GetAvailableFixtureTypes()
        {
            try
            {
                return MainWindow.GetAvailableFixtureTypes();
            }
            catch
            {
                return new string[0];
            }
        }

        // Create the OnPropertyChanged method to raise the event
        // The calling member's name will be used as the parameter.
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

    }

        public class FixtureType
        {
            private MidiApp.Common.FixtureTypeDefinition def;

            public FixtureType(string type)
            {
                def = MainWindow.GetFixtureDefinitionOrDefault(type);
                if (def == null)
                {
                    def = new MidiApp.Common.FixtureTypeDefinition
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
                }
            }

            public double PanRange => def.PanRange;
            public double TiltRange => def.TiltRange;
            public bool PanInvert => def.PanInvert;
            public bool TiltInvert => def.TiltInvert;
            public int PanDMX_BASE => def.PanDMXBase;
            public int TiltDMX_BASE => def.TiltDMXBase;
            public int ZoomDMX_BASE => def.ZoomDMXBase;
            public int IrisDMX_BASE => def.IrisDMXBase;
        }
}

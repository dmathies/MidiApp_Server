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

        [field: NonSerialized()]
        private FixtureType Fixture_Type = new MidiApp.FixtureType("Pointe");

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

        public FixtureType FixtureType { get => Fixture_Type; }

        public string FixtureTypeName { get => fixtureTypeName; }

        public void setFixtureType (string type)
        {
            // create a FixtureType from the named definition (falls back to a default if not found)
            Fixture_Type = new FixtureType(type);
            fixtureTypeName = type;
        }

        public static string[] GetAvailableFixtureTypes()
        {
            try
            {
                return MainWindow.GetAvailableFixtureTypes();
            }
            catch
            {
                return new[] { "Pointe", "MegaPointe", "Perseo-S", "K10", "Alpha", "Mythos", "Mythos2" };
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
        private double m_PanRange;
        private double m_TiltRange;
        private bool m_PanInvert;
        private bool m_TiltInvert;
        private int m_PanDmxBaseChannel;
        private int m_TiltDmxBaseChannel;
        private int m_ZoomDmxChannel;
        private int m_IrisDmxChannel;
        private double m_ZoomMin;
        private double m_ZoomMax;
        private double m_irisMin;
        private double m_irisMax;
        private double m_PanOffset;

        public FixtureType(FixtureTypeDefinition def)
        {
            if (def == null)
                throw new ArgumentNullException(nameof(def));

            m_PanRange = def.PanRange;
            m_TiltRange = def.TiltRange;
            m_PanInvert = def.PanInvert;
            m_TiltInvert = def.TiltInvert;
            m_PanDmxBaseChannel = def.PanDMXBase;
            m_TiltDmxBaseChannel = def.TiltDMXBase;
            m_ZoomDmxChannel = def.ZoomDMXBase;
            m_IrisDmxChannel = def.IrisDMXBase;
            m_ZoomMin = def.ZoomMin;
            m_ZoomMax = def.ZoomMax;
            m_irisMin = def.IrisMin;
            m_irisMax = def.IrisMax;
            m_PanOffset = def.PanOffset;
        }

        // compatibility constructor: lookup definition by name and construct
        public FixtureType(String type)
        {
            FixtureTypeDefinition def = MainWindow.GetFixtureDefinitionOrDefault(type);
            if (def == null)
            {
                // fallback to sensible defaults for Pointe
                def = new FixtureTypeDefinition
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

            m_PanRange = def.PanRange;
            m_TiltRange = def.TiltRange;
            m_PanInvert = def.PanInvert;
            m_TiltInvert = def.TiltInvert;
            m_PanDmxBaseChannel = def.PanDMXBase;
            m_TiltDmxBaseChannel = def.TiltDMXBase;
            m_ZoomDmxChannel = def.ZoomDMXBase;
            m_IrisDmxChannel = def.IrisDMXBase;
            m_ZoomMin = def.ZoomMin;
            m_ZoomMax = def.ZoomMax;
            m_irisMin = def.IrisMin;
            m_irisMax = def.IrisMax;
            m_PanOffset = def.PanOffset;
        }

        public double PanRange { get => m_PanRange; }
        public double TiltRange { get => m_TiltRange; }
        public bool PanInvert { get => m_PanInvert; }
        public bool TiltInvert { get => m_TiltInvert; }
        public int PanDMX_BASE { get => m_PanDmxBaseChannel; }
        public int TiltDMX_BASE { get => m_TiltDmxBaseChannel; }
        public int ZoomDMX_BASE { get => m_ZoomDmxChannel; }
        public int IrisDMX_BASE { get => m_IrisDmxChannel; }
    }
}

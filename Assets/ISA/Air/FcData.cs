// Ported from ISA Flight Core (ISA_FC_Data.c, Configs/Aircraft/ISA_FC_F16C.conf). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    public enum EngineType : byte { Jet }

    [System.Serializable]
    public class MassData
    {
        [Tooltip("Empty mass [kg]")] public float emptyMass = 9000f;
        [Tooltip("Internal fuel at spawn and its largest amount [kg]")] public float fuelCapacity = 3000f;
        [Tooltip("Stores and pilot [kg]")] public float payload = 0f;
        public float maxMass = 19000f;
        public Vector3 centreOfGravity = new Vector3(0, 1.8f, 0);
        public float inertiaPitch = 75000f;
        public float inertiaYaw = 85000f;
        public float inertiaRoll = 13000f;
    }

    [System.Serializable]
    public class AeroData
    {
        [Header("Lift")]
        public float wingArea = 28f;
        public float wingSpan = 10f;
        public float liftZero = 0.05f;
        public float liftSlope = 4.2f;
        public float liftMax = 1.5f;
        public float liftMaxNegative = 0.9f;
        public float stallAngle = 28f;
        public float stallWidth = 12f;
        public float flatPlate = 1.1f;
        public float supersonicLiftFactor = 0.7f;
        public float groundEffect = 0.12f;
        [Header("Drag")]
        public float dragZero = 0.018f;
        public float inducedDrag = 0.12f;
        public float waveDragStart = 0.9f;
        public float waveDragPeak = 1.1f;
        public float waveDrag = 0.035f;
        public float waveDragSupersonic = 0.7f;
        public float dragSeparated = 1.2f;
        public float dragGear = 0.025f;
        public float dragAirbrake = 0.06f;
        public float sideForce = 0.8f;
        public float dragStores = 0f;
        public float spoilerLiftLoss = 0f;
        [Header("Sweep")]
        public bool variableSweep;
        public float sweepStartMach = 0.6f;
        public float sweepEndMach = 1.1f;
        public float sweepRate = 0.12f;
        public float sweptLift = 0.72f;
        public float sweptInducedDrag = 1.9f;
        public float sweptWaveDrag = 0.6f;
        [Header("Flaps")]
        public float flapLift = 0.35f;
        public float flapDrag = 0.045f;
        public bool autoFlaps;
        public float autoFlapGearFull = 240f;
        public float autoFlapGearNone = 370f;
        public float autoFlapCleanFull = 180f;
        public float autoFlapCleanNone = 250f;
    }

    [System.Serializable]
    public class EngineData
    {
        public EngineType type;
        public int count = 1;
        [Header("Thrust")]
        public float thrustMilitary = 76000f;
        public float thrustAfterburner = 127000f;
        public float idleThrust = 0.06f;
        public float densityPower = 0.8f;
        public float ramMilitaryA = -0.2f;
        public float ramMilitaryB = 0.15f;
        public float ramAfterburnerA = 0f;
        public float ramAfterburnerB = 0.2f;
        public float thrustMachLimit = 2.5f;
        [Header("Vectoring")]
        public float vectorAngle = 0f;
        public float vectorArm = 7f;
        public bool vectorYaw;
        public float reverseThrust = 0f;
        [Header("Response")]
        public float afterburnerDetent = 0.8f;
        public float afterburnerLeast = 0.25f;
        public float afterburnerTime = 0.8f;
        public float idleRpm = 0.65f;
        public float spoolUpTime = 1.8f;
        public float spoolDownTime = 1.5f;
        public float startTime = 12f;
        public float jfsTime = 3f;
        public float shutdownTime = 5f;
        [Header("Fuel")]
        public float fuelIdle = 0.15f;
        public float fuelMilitary = 1.5f;
        public float fuelAfterburner = 7f;
        public float fuelScale = 1f;
    }

    [System.Serializable]
    public class ControlData
    {
        [Header("Fly by wire")]
        public float aoaGStart = 0f;
        public float aoaGKnee = 20.4f;
        public float kneeG = 7.3f;
        public bool landingGains;
        public float gearAoa = 15f;
        public float gearAoaKnee = 13f;
        public float cat3Aoa = 17f;
        public float cat3Roll = 0.65f;
        public float gearRoll = 1f;
        public float rudderFadeStart = 0f;
        public float rudderFadeEnd = 26f;
        public bool rollOnPath;
        [Header("Law")]
        public bool flyByWire = true;
        public float maxG = 9f;
        public float minG = -3f;
        public float maxAoa = 25f;
        public float minAoa = -8f;
        public float aoaLimiterGain = 3f;
        public float gFeedback = 0.5f;
        public bool autoTrim = true;
        public float trimAoa = 2f;
        public float supersonicControl = 1f;
        public float breakingG = 0f;
        [Header("Pitch")]
        public float maxPitchRate = 40f;
        public float maxPitchAccel = 170f;
        public float pitchTime = 0.25f;
        public float pitchStability = 1.5f;
        [Header("Roll")]
        public float maxRollRate = 270f;
        public float maxRollAccel = 600f;
        public float rollTime = 0.2f;
        public float highAoaRoll = 0.4f;
        [Header("Yaw")]
        public float maxYawRate = 20f;
        public float maxYawAccel = 60f;
        public float yawTime = 0.4f;
        public float yawStability = 3f;
        [Header("Authority / stall")]
        public float fullControlPressure = 8000f;
        public float stallPitchDown = 0.8f;
        public float stallRollDrop = 0.6f;
        [Header("Keyboard")]
        public float stickRate = 2.5f;
        public float stickReturnRate = 4f;
        public float throttleRate = 0.35f;
        public float stickExpo = 1f;
    }

    [System.Serializable]
    public class Wheel
    {
        [Tooltip("Bottom of the tyre with the leg fully stretched [m]")] public Vector3 position;
        [Tooltip("Largest steering angle [deg], 0: not steered")] public float steer;
        public bool brake = true;
    }

    [System.Serializable]
    public class GearData
    {
        public List<Wheel> wheels = new List<Wheel>();
        [Header("Legs")]
        public float staticCompression = 0.2f;
        public float travel = 0.5f;
        public float damping = 0.7f;
        public float maxSinkRate = 5f;
        public float retractTime = 4f;
        public bool retractable = true;
        [Header("Tyres")]
        public float rollingFriction = 0.025f;
        public float brakeFriction = 0.5f;
        public float sideFriction = 0.8f;
        public float gripStiffness = 2.5f;
        public float steerFadeSpeed = 60f;
        public float steerAtSpeed = 0.1f;
        public float steerLoad = 0.35f;
        public float tipResistance = 0.6f;
        public float yawHold = 4f;
    }

    [System.Serializable]
    public class StructureData
    {
        [Tooltip("Points of the airframe that must not hit anything")] public List<Vector3> points = new List<Vector3>();
        public float hitPoints = 100f;
        public float radarSection = 5f;
        public float crashImpactSpeed = 3f;
        public float crashSlideSpeed = 40f;
        public float slideFriction = 0.45f;
        public string wreckEffect;
    }

    [CreateAssetMenu(menuName = "ISA/Air/Aircraft Data", fileName = "AircraftData")]
    public class AircraftData : ScriptableObject
    {
        public string displayName = "Aircraft";
        public MassData mass = new MassData();
        public AeroData aero = new AeroData();
        public EngineData engine = new EngineData();
        public ControlData control = new ControlData();
        public GearData gear = new GearData();
        public StructureData structure = new StructureData();
        public PlaceholderData placeholder = new PlaceholderData();
        public HudData hud = new HudData();
        [Tooltip("Weapons and radar. Left out: an unarmed aircraft")] public CombatData combat;
        public List<PartData> parts = new List<PartData>();
        [Tooltip("Cockpit with live screens")] public CockpitData cockpit;
        public FxData fx;
        public HandsData hands;

        /// <summary>Resources/Data/&lt;name&gt;.json (converted from the .conf by Tools/conf2json.py)</summary>
        public static AircraftData Load(string name)
        {
            var text = Resources.Load<TextAsset>("Data/" + name);
            if (text == null) return null;
            var d = CreateInstance<AircraftData>();
            d.combat = null; d.cockpit = null; d.fx = null; d.hands = null;
            JsonUtility.FromJsonOverwrite(text.text, d);
            d.name = name;
            if (!text.text.Contains("\"fx\"")) d.fx = null;
            d.Complete();
            return d;
        }

        /// <summary>What a .conf may leave out (ISA_FC_AircraftData.Load)</summary>
        public void Complete()
        {
            if (hud == null) hud = new HudData();
            if (combat != null && string.IsNullOrEmpty(combat.arsenal)) combat = null;
            if (cockpit != null && cockpit.switches.Count == 0 && cockpit.eye == Vector3.zero) cockpit = null;
            if (hands != null && hands.stick == Vector3.zero) hands = null;
            if (fx == null || fx.nozzles == null)
            {
                bool had = fx != null;
                if (!had)
                {
                    fx = new FxData();
                    Vector3 middle = mass.centreOfGravity;
                    float size = placeholder.length;
                    fx.wingtip = new Vector3(aero.wingSpan * 0.5f, middle.y, -1.5f);
                    fx.strake = new Vector3(1.2f, middle.y + 0.4f, 0.5f);
                    fx.body = new Vector3(0, middle.y, -size * 0.03f);
                    fx.strakes = false;
                    fx.contrailHeight = 8000;
                    fx.bingoFuel = mass.fuelCapacity * 0.2f;
                }
                fx.nozzles = new List<Vector3>();
            }
            if (fx.nozzles.Count == 0)
                for (int n = 0; n < engine.count; n++)
                    fx.nozzles.Add(new Vector3((n - (engine.count - 1) * 0.5f) * 1.4f, mass.centreOfGravity.y, -placeholder.length * 0.42f));
            if (combat != null && !combat.Prepare())
            {
                Debug.LogWarning($"[ISA_FC] armament of '{name}' is incomplete, flying unarmed");
                combat = null;
            }
        }

        /// <summary>F-16C Block 52 (ISA_FC_F16C.conf)</summary>
        public static AircraftData F16C()
        {
            var d = CreateInstance<AircraftData>();
            d.name = d.displayName = "F-16C Block 52";
            var m = d.mass; m.emptyMass = 8900; m.fuelCapacity = 3200; m.payload = 400;
            m.centreOfGravity = new Vector3(0, 1.64f, 0); m.inertiaPitch = 75700; m.inertiaYaw = 85500; m.inertiaRoll = 12900;
            var a = d.aero; a.wingArea = 27.9f; a.wingSpan = 9.96f; a.liftSlope = 5.4f; a.liftMax = 1.7f; a.stallAngle = 28;
            a.stallWidth = 8; a.flapLift = 0.55f; a.dragZero = 0.0175f; a.inducedDrag = 0.09f; a.autoFlaps = true;
            var e = d.engine; e.count = 1; e.thrustMilitary = 90000; e.thrustAfterburner = 160000; e.ramMilitaryA = -0.35f;
            e.ramMilitaryB = 0.24f; e.ramAfterburnerA = -0.25f; e.ramAfterburnerB = 0.24f; e.idleRpm = 0.68f;
            e.startTime = 40; e.jfsTime = 8; e.shutdownTime = 9;
            var c = d.control; c.maxG = 9; c.maxAoa = 25.2f; c.maxRollRate = 308; c.aoaGStart = 15; c.landingGains = true;
            c.cat3Aoa = 16; c.fullControlPressure = 2500; c.gearAoa = 21; c.gearAoaKnee = 18; c.cat3Roll = 0.6f;
            c.gearRoll = 0.55f; c.rudderFadeStart = 14; c.rollOnPath = true;
            var g = d.gear; g.maxSinkRate = 9;
            g.wheels.Add(new Wheel { position = new Vector3(0, -0.16f, 3.25f), steer = 45, brake = false });
            g.wheels.Add(new Wheel { position = new Vector3(-1.105f, -0.16f, -0.79f), steer = 0, brake = true });
            g.wheels.Add(new Wheel { position = new Vector3(1.105f, -0.16f, -0.79f), steer = 0, brake = true });
            var s = d.structure; s.radarSection = 1.5f; s.crashImpactSpeed = 5;
            s.points.AddRange(new[]
            {
                new Vector3(0, 1.85f, 7.8f), new Vector3(0, 1.38f, -5.7f), new Vector3(-4.82f, 1.95f, -1.4f),
                new Vector3(4.82f, 1.95f, -1.4f), new Vector3(0, 1.05f, 1f), new Vector3(0, 5.2f, -5.9f), new Vector3(0, 3.23f, 4f),
            });
            return d;
        }
    }
}

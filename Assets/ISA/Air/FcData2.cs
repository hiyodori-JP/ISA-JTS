// Ported from ISA Flight Core (ISA_FC_Data.c, ISA_FC_Airframe.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>One moving part of an airframe: a model whose origin lies on its hinge</summary>
    [System.Serializable]
    public class PartData
    {
        public string model;
        public Vector3 hinge;
        public Vector3 axis = Vector3.right;
        public float pitch, roll, yaw, throttle, flaps, airbrake, hook, canopy, aoa, offset;
        public float min = -90f, max = 90f;
        public float retract, door, cycle, spin, steer, nozzle, turns, around;
        public int parent = -1;
        public bool gear, stowed;
    }

    [System.Serializable]
    public class PlaceholderData
    {
        public bool show = true;
        public float length = 15f;
    }

    [System.Serializable]
    public class HudData
    {
        public bool show = true;
        public float scale = 1f;
        public float approachAoa = 13f;
    }

    public enum SwitchKind { Toggle, Knob, Button, Handle, Guard }

    [System.Serializable]
    public class SwitchData
    {
        public string id;
        public string name;
        public Vector3 position;
        public Vector3 up = Vector3.up;
        public Vector3 on = Vector3.forward;
        public float radius = 0.012f;
        public int kind;
        public int positions = 2;
        public int start;
        public string places;
        public string model;
        public Vector3 pivot;
        public Vector3 axis = Vector3.right;
        public List<float> turns = new List<float>();
        public List<float> slides = new List<float>();
    }

    [System.Serializable]
    public class GaugeTerm
    {
        public int value;
        public bool slide;
        public Vector3 centre;
        public Vector3 axis = Vector3.right;
        public List<float> @in = new List<float>();
        public List<float> @out = new List<float>();
    }

    [System.Serializable]
    public class GaugeData
    {
        public string name;
        public string model;
        public Vector3 pivot;
        public List<GaugeTerm> terms = new List<GaugeTerm>();
    }

    [System.Serializable]
    public class CockpitData
    {
        public string screens;
        public string layout;
        public Vector3 eye;
        public float hudHalf = 0.12f;
        public float hudBottom, hudTop, hudZ, hudBottomZ, hudTopZ;
        public float hudScale = 0.8f;
        public string toggle, knob, handle, guard;
        public List<SwitchData> switches = new List<SwitchData>();
        public List<GaugeData> gauges = new List<GaugeData>();
    }

    [System.Serializable]
    public class HandsData
    {
        public Vector3 stick, stickTurn, throttle, throttleTurn, throttleAxle;
        public float throttleSwing = 26f;
    }

    [System.Serializable]
    public class FxData
    {
        public List<Vector3> nozzles = new List<Vector3>();
        public Vector3 wingtip = new Vector3(4.8f, 1.9f, -1.5f);
        public bool strakes = true;
        public Vector3 strake = new Vector3(1, 2.2f, 0.5f);
        public Vector3 body = new Vector3(0, 1.9f, -0.5f);
        public float contrailHeight = 8000f;
        public float bingoFuel = 680f;
    }
}

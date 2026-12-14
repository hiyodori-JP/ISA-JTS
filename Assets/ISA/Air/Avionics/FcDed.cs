// Ported from ISA Flight Core (ISA_FC_Ded.c). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// The data entry display and its keypad (ICP) and dobber (DCS).
    /// 最適化: 行は 10 Hz で作り直してキャッシュ、キー操作の直後だけ即時更新。表はすべて static。
    /// 座標は世界座標(原点移動に依存しない)で表示・入力する。
    /// </summary>
    public class FcDed
    {
        const float FEET = 3.28084f, KNOTS = 1.94384f, MILE = 1852f, REFRESH = 0.1f;
        static readonly string[] Priority = { "", "ILS", "ALOW", "", "STPT", "CRUS", "TIME", "MARK", "FIX", "ACAL" };
        static readonly string[] ListPages = { "MISC", "DEST", "BNGO", "VIP", "NAV", "MAN", "INS", "EWS", "MODE", "VRP" };
        static readonly string[] MiscPages = { "HARM", "CORR", "MAGV", "OFP", "INSM", "LASR", "GPS", "DRNG", "BULL", "WPT" };
        static readonly string[] Knobs = { "OFF", "STOR HDG", "NORM", "NAV", "CAL", "INFLT", "ATT" };
        static readonly string[] Heads = { "VIP-TO-TGT", "VIP-TO-PUP", "TGT-TO-VRP", "TGT-TO-PUP" };
        static readonly string[] Answers = { "UNKNOWN", "FRIEND", "HOSTILE" };

        readonly FcAvionics av;
        public string Page { get; private set; } = "CNI";
        string before = "CNI";
        int field;
        string typed = "";
        int edit = 1, cruise, sub;
        bool wind;
        Vector3 here;
        readonly List<string> lines = new List<string>(8);
        readonly List<string> table = new List<string>(5);
        readonly List<FcTarget> friends = new List<FcTarget>(4);
        float builtAt = -1f;

        public FcDed(FcAvionics avionics) { av = avionics; }

        void Open(string page)
        {
            Page = page;
            field = 0;
            typed = "";
            sub = 0;
            builtAt = -1f;
        }

        public void Key(string key, FcState state)
        {
            builtAt = -1f;
            here = av.Here(state.position);
            if (key == "COM1" || key == "COM2" || key == "IFF" || key == "LIST")
            {
                if (Page == key) Open(before);
                else { before = Page; Open(key); }
                return;
            }
            if (key == "A-A" || key == "A-G" || key == "WX") return;
            if (Page == "LIST" && (key == "RCL" || key == "ENTR")) { Open(key == "RCL" ? "INTG" : "DLNK"); return; }
            if (Page == "MISC" && key == "RCL") { Open("HMCS"); return; }
            if (key == "RCL") { if (typed.Length > 0) typed = typed.Substring(0, typed.Length - 1); return; }
            if (key == "ENTR") { Enter(); return; }
            if (key == "INC" || key == "DEC") { Step(key == "INC"); return; }
            int number = key.Length == 1 && char.IsDigit(key[0]) ? key[0] - '0' : -1;
            if (Page == "CNI")
            {
                if (number >= 0 && Priority[number] != "") Open(Priority[number]);
            }
            else if (Page == "LIST") { if (number >= 0) Open(ListPages[number]); }
            else if (Page == "MISC") { if (number >= 0) Open(MiscPages[number]); }
            else if (Page == "LASR" && (field == 2 || field == 3))
            {
                if (key == "0" && field == 2) FcLaser.TrainAg = !FcLaser.TrainAg;
                else if (key == "0") FcLaser.TrainAa = !FcLaser.TrainAa;
            }
            else if (Fields() > 0 && (typed.Length < 6 || Page == "STPT" && field == 1 && typed.Length < 10)) typed += key;
        }

        public void Dobber(string way)
        {
            builtAt = -1f;
            if (way == "RTN") { Open("CNI"); return; }
            if (way == "SEQ")
            {
                switch (Page)
                {
                    case "CNI": wind = !wind; break;
                    case "CRUS": cruise = (cruise + 1) % 3; break;
                    case "CMDS": Open("CHAFF"); break;
                    case "CHAFF": Open("FLARE"); break;
                    case "FLARE": Open("EWS"); break;
                    case "EWS": Open("CMDS"); break;
                    default:
                        int subs = SubPages();
                        if (subs > 1) sub = (sub + 1) % subs;
                        break;
                }
                return;
            }
            int fields = Fields();
            if (fields == 0) return;
            field = (field + (way == "UP" ? -1 : 1) + fields) % fields;
            typed = "";
        }

        int SubPages()
        {
            switch (Page)
            {
                case "VIP": case "NAV": case "INS": case "VRP": case "HMCS": case "GPS": return 2;
                case "OFP": return 4;
            }
            return 1;
        }

        int Fields()
        {
            switch (Page)
            {
                case "ILS": return 3;
                case "LASR": return 5;
                case "ALOW": return 2;
                case "STPT": return 3;
                case "BNGO": return 1;
                case "CMDS": return 2;
                case "CHAFF": case "FLARE": return 4;
                case "COM1": case "COM2": return 1;
            }
            return 0;
        }

        void Step(bool up)
        {
            int way = up ? 1 : -1;
            if (Page == "TIME")
            {
                if (up) av.hackRunning = !av.hackRunning;
                else { av.hackRunning = false; av.hack = 0f; }
            }
            else if (Page == "CHAFF" || Page == "FLARE") edit = (edit - 1 + way + 4) % 4 + 1;
            else if (Page == "COM1") av.uhf = (av.uhf - 1 + way + 20) % 20 + 1;
            else if (Page == "COM2") av.vhf = (av.vhf - 1 + way + 20) % 20 + 1;
            else av.StepPoint(way);
        }

        void Enter()
        {
            if (Page == "MARK") { av.Mark(here); return; }
            if (typed == "") return;
            int.TryParse(typed, out int value);
            switch (Page)
            {
                case "ILS":
                    if (field == 0 && value == 0) av.tacanY = !av.tacanY;
                    else if (field == 0 && value <= 126) av.tacan = value;
                    else if (field == 1 && value >= 10810 && value <= 11195) av.ils = value;
                    else if (field == 2 && value <= 360) av.course = value % 360;
                    break;
                case "ALOW":
                    if (field == 0) av.caraLow = value; else av.floor = value;
                    break;
                case "BNGO": av.bingoPounds = value; break;
                case "LASR":
                    if (field <= 1 && !FcLaser.IsCode(value)) return;
                    if (field == 0) FcLaser.TgpCode = value;
                    else if (field == 1) FcLaser.LstCode = value;
                    else if (field == 4 && value >= 0 && value <= 176) FcLaser.LaserTime = value;
                    break;
                case "STPT":
                    if (field == 0)
                    {
                        if (value > 0 && value < FcAvionics.POINTS) av.point = value;
                        break;
                    }
                    double3 at = WorldSpace.ToWorld(av.Point());
                    if (field == 1)
                    {
                        int half = typed.Length / 2;
                        if (half * 2 != typed.Length) return;
                        int square = (int)Mathf.Pow(10, 5 - half);
                        int.TryParse(typed.Substring(0, half), out int e);
                        int.TryParse(typed.Substring(half, half), out int n);
                        at.x = e * square + square / 2;
                        at.z = n * square + square / 2;
                    }
                    else at.y = value / FEET + FcMath.SeaLevel;
                    av.SetPoint(av.point, WorldSpace.ToLocal(at));
                    break;
                case "COM1": av.uhf = Mathf.Clamp(value, 1, 20); break;
                case "COM2": av.vhf = Mathf.Clamp(value, 1, 20); break;
                case "CMDS":
                    if (av.cmds != FcAvionics.CMDS_STBY) break;
                    if (field == 0) av.bingoChaff = value; else av.bingoFlare = value;
                    break;
                case "CHAFF": case "FLARE": Programme(value); break;
            }
            typed = "";
        }

        void Programme(int value)
        {
            if (av.cmds != FcAvionics.CMDS_STBY) return;
            FcProgram p = av.programs[edit - 1];
            bool chaff = Page == "CHAFF";
            float seconds = value * 0.01f;
            int count = Mathf.Clamp(value, 0, 99);
            float gap = Mathf.Clamp(seconds, 0.02f, 10f), rest = Mathf.Clamp(seconds, 0.5f, 150f);
            switch (field)
            {
                case 0: if (chaff) p.chaffBurst = count; else p.flareBurst = count; break;
                case 1: if (chaff) p.chaffGap = gap; else p.flareGap = gap; break;
                case 2: if (chaff) p.chaffSalvos = count; else p.flareSalvos = count; break;
                default: if (chaff) p.chaffRest = rest; else p.flareRest = rest; break;
            }
        }

        string Field(int index, string value)
        {
            if (index != field) return value;
            return typed != "" ? "*" + typed + "_*" : "*" + value + "*";
        }

        static string Pad(string text, int width) => text.PadLeft(width);

        static string Clock(int seconds) =>
            (seconds / 3600 % 100).ToString("00") + ":" + (seconds / 60 % 60).ToString("00") + ":" + (seconds % 60).ToString("00");

        static int Bearing(Vector3 way) => way.sqrMagnitude > 1f ? Mathf.RoundToInt(FcMath.Heading(way)) % 360 : 0;

        /// <summary>The five lines of the display. Rebuilt at most ten times a second</summary>
        public List<string> Lines(FcState state)
        {
            float now = Time.unscaledTime;
            if (builtAt >= 0f && now - builtAt < REFRESH) return lines;
            builtAt = now;
            Build(state);
            return lines;
        }

        void Build(FcState state)
        {
            lines.Clear();
            here = av.Here(state.position);
            double3 hereWorld = WorldSpace.ToWorld(here);
            int point = av.point;
            Vector3 at = av.Point();
            double3 atWorld = WorldSpace.ToWorld(at);
            Vector3 way = at - here;
            way.y = 0f;
            float miles = way.magnitude / MILE;
            int bearing = Bearing(way);
            Vector3 ground = state.velocity;
            ground.y = 0f;
            float knots = ground.magnitude * KNOTS;
            int fuel = Mathf.RoundToInt(av.total);
            int time = FcWeather.Clock;
            string clock = Clock(time);
            string tag = "  " + point;
            string distance = miles.ToString("F1");
            int east = (int)atWorld.x, north = (int)atWorld.z;
            int feet = Mathf.RoundToInt(FcMath.AboveSea(at.y) * FEET);
            switch (Page)
            {
                case "CNI":
                    lines.Add(" UHF " + Pad(av.uhf.ToString(), 6) + "   STPT ^" + Pad(point.ToString(), 3));
                    lines.Add(wind ? "               WIND ---" : "");
                    lines.Add(" VHF " + Pad(av.vhf.ToString(), 6) + "   " + clock);
                    lines.Add(av.hack > 0f ? "              " + Clock((int)av.hack) : "");
                    lines.Add(" M1 34CS 7000    T" + Pad(av.tacan + (av.tacanY ? "Y" : "X"), 4));
                    break;
                case "LIST":
                    lines.Add("           LIST" + tag);
                    lines.Add(" 1DEST 2BNGO 3VIP RINTG");
                    lines.Add(" 4NAV  5MAN  6INS EDLNK");
                    lines.Add(" 7EWS  8MODE 9VRP 0MISC");
                    break;
                case "ILS":
                    lines.Add("TCN  T/R    ILS  ON");
                    lines.Add("");
                    lines.Add("CHAN " + Field(0, av.tacan.ToString()) + (av.tacanY ? "Y" : "X") + "  FRQ "
                        + Field(1, (av.ils / 100) + "." + (av.ils % 100).ToString("00")));
                    lines.Add("CRS  " + Field(2, av.course.ToString("000")));
                    lines.Add("BRG " + bearing.ToString("000") + "   " + distance + " NM");
                    break;
                case "INS":
                {
                    int tenths = (int)(av.align / 6f);
                    string minutes = (tenths / 10).ToString("00") + "." + tenths % 10;
                    bool blink = Time.time % 0.8f < 0.45f;
                    string ready = av.insReady && (!av.insFull || blink) ? "RDY" : "";
                    string code = av.insStatus.ToString("00");
                    if (av.insKnob == 0) { minutes = "--.-"; code = "--"; }
                    int heading = Mathf.RoundToInt(FcMath.Heading(state.forward)) % 360;
                    if (sub == 1)
                    {
                        lines.Add("    INS INFLT ALIGN" + tag);
                        lines.Add("");
                        lines.Add(" COMPASS HDG   *" + heading.ToString("000") + "*");
                        lines.Add("MODE " + Knobs[Mathf.Clamp(av.insKnob, 0, Knobs.Length - 1)]);
                        break;
                    }
                    int salt = Mathf.RoundToInt(FcMath.AboveSea(state.position.y) * FEET);
                    lines.Add("  INS   " + minutes + "/" + code + " " + ready + tag);
                    lines.Add("  E    " + (int)hereWorld.x);
                    lines.Add("  N    " + (int)hereWorld.z);
                    lines.Add("  SALT  " + salt + "FT");
                    lines.Add("THDG " + heading.ToString("000") + "     G/S " + Mathf.RoundToInt(knots));
                    break;
                }
                case "ALOW":
                    lines.Add("      ALOW" + tag);
                    lines.Add("");
                    lines.Add("CARA ALOW " + Field(0, av.caraLow.ToString()) + " FT");
                    lines.Add("MSL FLOOR " + Field(1, av.floor.ToString()) + " FT");
                    break;
                case "STPT":
                    lines.Add("      STPT " + Field(0, point.ToString()) + "  MAN");
                    lines.Add("GRID " + Field(1, Mod(east).ToString("00000") + Mod(north).ToString("00000")));
                    lines.Add("ELEV " + Field(2, feet.ToString()) + " FT");
                    lines.Add("BRG " + bearing.ToString("000") + "   " + distance + " NM");
                    break;
                case "CRUS":
                {
                    int eta = knots > 50f ? (int)(miles / knots * 3600f) : 0;
                    int flow = Mathf.RoundToInt(av.flow);
                    if (cruise == 0)
                    {
                        lines.Add("      CRUS TOS" + tag);
                        lines.Add("SYSTEM " + clock);
                        lines.Add("ETA    " + Clock(time + eta));
                        lines.Add("GS     " + Mathf.RoundToInt(knots) + " KT");
                        break;
                    }
                    int home = point;
                    if (cruise == 2)
                    {
                        home = 1;
                        Vector3 back = av.points[1] - here;
                        back.y = 0f;
                        miles = back.magnitude / MILE;
                    }
                    int left = knots > 50f ? Mathf.Max(0, (int)(fuel - flow * miles / knots)) : fuel;
                    lines.Add((cruise == 2 ? "      CRUS HOME" : "      CRUS RNG") + "  " + home);
                    lines.Add("FUEL  " + fuel + " LB");
                    lines.Add("AT PT " + left + " LB");
                    lines.Add("FF    " + flow + " LB/H");
                    break;
                }
                case "TIME":
                    lines.Add("      TIME" + tag);
                    lines.Add("");
                    lines.Add("SYSTEM " + clock);
                    lines.Add("HACK   " + Clock((int)av.hack));
                    break;
                case "MARK":
                {
                    double3 w = WorldSpace.ToWorld(state.position);
                    lines.Add("      MARK OFLY  " + av.nextMark);
                    lines.Add("E    " + (int)w.x);
                    lines.Add("N    " + (int)w.z);
                    break;
                }
                case "FIX":
                    lines.Add("      FIX" + tag);
                    lines.Add("OFLY");
                    break;
                case "ACAL":
                    lines.Add("      ACAL" + tag);
                    lines.Add("ALT  " + Mathf.RoundToInt(FcMath.AboveSea(state.position.y) * FEET) + " FT");
                    break;
                case "BNGO":
                    lines.Add("      BINGO" + tag);
                    lines.Add("");
                    lines.Add("SET   " + Field(0, av.bingoPounds.ToString()) + " LB");
                    lines.Add("TOTAL " + fuel + " LB");
                    break;
                case "CMDS":
                    lines.Add("      CMDS BINGO");
                    lines.Add("CH " + Field(0, av.bingoChaff.ToString()));
                    lines.Add("FL " + Field(1, av.bingoFlare.ToString()));
                    lines.Add("FDBK ON  REQCTR ON");
                    break;
                case "CHAFF":
                case "FLARE":
                {
                    FcProgram p = av.programs[edit - 1];
                    bool flare = Page == "FLARE";
                    lines.Add("   CMDS " + Page + "  PGM " + edit);
                    lines.Add("BQ " + Field(0, (flare ? p.flareBurst : p.chaffBurst).ToString()));
                    lines.Add("BI " + Field(1, (flare ? p.flareGap : p.chaffGap).ToString("F2")));
                    lines.Add("SQ " + Field(2, (flare ? p.flareSalvos : p.chaffSalvos).ToString()));
                    lines.Add("SI " + Field(3, (flare ? p.flareRest : p.chaffRest).ToString("F2")));
                    break;
                }
                case "MISC":
                    lines.Add("           MISC" + tag);
                    lines.Add(" 1CORR 2MAGV 3OFP RHMCS");
                    lines.Add(" 4INSM 5LASR 6GPS");
                    lines.Add(" 7DRNG 8BULL 9WPT 0HARM");
                    break;
                case "LASR":
                    lines.Add("      LASER" + tag);
                    lines.Add("TGP CODE " + Field(0, FcLaser.TgpCode.ToString()));
                    lines.Add("LST CODE " + Field(1, FcLaser.LstCode.ToString()));
                    lines.Add("A-G:" + Field(2, FcLaser.TrainAg ? "TRNG" : "CMBT") + " A-A:" + Field(3, FcLaser.TrainAa ? "TRNG" : "CMBT"));
                    lines.Add("LASER ST TIME " + Field(4, FcLaser.LaserTime.ToString()) + " SEC");
                    break;
                case "MODE":
                    lines.Add("      MODE");
                    lines.Add("");
                    lines.Add("    NAV");
                    break;
                case "COM1":
                case "COM2":
                    lines.Add(Page == "COM1" ? "      UHF" : "      VHF");
                    lines.Add("");
                    lines.Add("PRE " + Field(0, (Page == "COM1" ? av.uhf : av.vhf).ToString()));
                    break;
                case "IFF":
                    lines.Add("      IFF ON");
                    lines.Add("M1  73   M2  5100");
                    lines.Add("M3  6400");
                    lines.Add("M4  A    MC  ON");
                    break;
                default:
                    MorePages(state, tag, east, north, feet, hereWorld, clock, knots);
                    break;
            }
            while (lines.Count < 5) lines.Add("");
        }

        static int Mod(int v) => ((v % 100000) + 100000) % 100000;

        void MorePages(FcState state, string tag, int east, int north, int feet, double3 hereWorld, string clock, float knots)
        {
            Vector3 ground = state.velocity;
            ground.y = 0f;
            int track = Bearing(ground);
            switch (Page)
            {
                case "DEST":
                    lines.Add("         DEST  DIR" + tag);
                    lines.Add("      E    " + east);
                    lines.Add("      N    " + north);
                    lines.Add("     ELEV  " + feet + "FT");
                    lines.Add("      TOS  --:--:--");
                    break;
                case "VIP":
                case "VRP":
                {
                    bool vrp = Page == "VRP";
                    lines.Add("      *" + Heads[sub + (vrp ? 2 : 0)] + "*");
                    lines.Add("      " + (vrp ? "TGT" : "VIP") + tag);
                    if (!av.designated)
                    {
                        lines.Add("     TBRG    ---");
                        lines.Add("      RNG    --- NM");
                        lines.Add("     ELEV    ---FT");
                        break;
                    }
                    Vector3 from = vrp ? av.designatedPoint : av.Point();
                    Vector3 to = vrp ? av.Point() : av.designatedPoint;
                    Vector3 leg = to - from;
                    leg.y = 0f;
                    lines.Add("     TBRG    " + Bearing(leg).ToString("000"));
                    lines.Add("      RNG    " + (leg.magnitude / MILE).ToString("F1") + " NM");
                    lines.Add("     ELEV    " + Mathf.RoundToInt(FcMath.AboveSea(av.designatedPoint.y) * FEET) + "FT");
                    break;
                }
                case "NAV":
                    if (sub == 0)
                    {
                        lines.Add("     NAV STATUS" + tag);
                        lines.Add(" SYS ACCUR    " + (av.insFull ? "HIGH" : av.nav ? "MED" : "LOW"));
                        lines.Add(" GPS ACCUR    HIGH");
                        lines.Add(" MSN DUR      30 DAYS");
                        lines.Add(" KEY VALID");
                    }
                    else
                    {
                        lines.Add("    NAV COMMANDS" + tag);
                        lines.Add("");
                        lines.Add("FILTER MODES  AUTO");
                        lines.Add("     RESET   GPS");
                        lines.Add("   ZEROIZE   GPS");
                    }
                    break;
                case "MAN":
                    lines.Add("      MAN" + tag);
                    lines.Add("WSPAN   35FT");
                    lines.Add("      MBAL");
                    lines.Add("RNG   0FT");
                    lines.Add("TOF   0.0SEC");
                    break;
                case "EWS":
                {
                    string mode = av.cmds == FcAvionics.CMDS_MAN ? "MAN " : av.cmds == FcAvionics.CMDS_SEMI ? "SEMI"
                        : av.cmds == FcAvionics.CMDS_AUTO ? "AUTO" : "OFF ";
                    lines.Add("       EWS CONTROLS" + tag);
                    lines.Add(" CH " + av.chaffCount.ToString("000") + "     REQJAM   OFF");
                    lines.Add(" FL " + av.flareCount.ToString("000") + "     FDBK      ON");
                    lines.Add(" MODE " + mode + "  REQCTR    ON");
                    lines.Add("            BINGO     ON");
                    break;
                }
                case "INTG":
                    lines.Add("      INTG" + tag);
                    lines.Add(" M1  73   M2  5100");
                    lines.Add(" M3  6400 M4  A");
                    lines.Add(av.iff < 0 ? " TGT  NO TGT" : " TGT  " + Answers[av.iff]);
                    break;
                case "DLNK":
                {
                    friends.Clear();
                    int count = 0;
                    foreach (FcTarget c in FcContacts.Targets)
                    {
                        if ((c.flags & FcTarget.FRIEND) == 0 || (c.flags & FcTarget.AIR) == 0) continue;
                        count++;
                        if (friends.Count < 4) friends.Add(c);
                    }
                    if (count == 0)
                    {
                        lines.Add("        DLNK" + tag);
                        lines.Add("  NO DLINK DATA");
                        break;
                    }
                    lines.Add("    DLNK  " + count + " FRIENDS" + tag);
                    for (int n = 0; n < friends.Count; n++)
                    {
                        Vector3 toFriend = friends[n].position - state.position;
                        int kfeet = Mathf.RoundToInt(FcMath.AboveSea(friends[n].position.y) * FEET / 1000f);
                        toFriend.y = 0f;
                        lines.Add("#" + (n + 1).ToString("00") + " " + Bearing(toFriend).ToString("000") + " "
                            + Mathf.RoundToInt(toFriend.magnitude / MILE) + "NM " + kfeet + "K");
                    }
                    break;
                }
                case "CORR":
                    lines.Add("          CORR" + tag);
                    break;
                case "MAGV":
                    lines.Add("       MAGV  AUTO" + tag);
                    lines.Add("");
                    lines.Add("         E 0.0");
                    break;
                case "OFP":
                    switch (sub)
                    {
                        case 0:
                            lines.Add("         OFP1" + tag);
                            lines.Add("  UFC  P07A   FCR  7010");
                            lines.Add("  MFD  P07A   FCC  P07B");
                            lines.Add("  SMS  P07A   DTE  P010");
                            lines.Add("  FDR  P30A   HUD  002E");
                            break;
                        case 1:
                            lines.Add("         OFP2" + tag);
                            lines.Add("  GPS  P07B   IFF  P03A");
                            lines.Add("  HK3  P07A   TGP  P07A");
                            lines.Add("  HK7  P07A  BLKR  P07B");
                            lines.Add(" FLCS  7072   NVP  P07A");
                            break;
                        case 2:
                            lines.Add("         OFP3" + tag);
                            lines.Add("  RWR  P07A  IECM  P07A");
                            lines.Add("  EID  P07B   MDF  M074");
                            lines.Add(" CMDS  P040  DLNK  P07B");
                            break;
                        default:
                            lines.Add("        DTC MISC");
                            lines.Add("");
                            lines.Add("  A/C TAIL  *ISA*");
                            lines.Add("  WPN DATA");
                            lines.Add("  RDR DATA");
                            break;
                    }
                    break;
                case "INSM":
                    lines.Add("          INSM");
                    lines.Add("");
                    lines.Add("        *      *");
                    break;
                case "GPS":
                    if (sub == 0)
                    {
                        lines.Add(" GPS INIT1   DSPL/ENTR");
                        lines.Add("      TIME   " + clock);
                        lines.Add("  MM/DD/YY   --/--/--");
                        lines.Add("       G/S   " + Mathf.RoundToInt(knots) + "KTS");
                        lines.Add("      MTRK   " + track.ToString("000"));
                    }
                    else
                    {
                        lines.Add(" GPS INIT2   DSPL/ENTR");
                        lines.Add("");
                        lines.Add("       E     " + (int)hereWorld.x);
                        lines.Add("       N     " + (int)hereWorld.z);
                        lines.Add("       ALT   " + Mathf.RoundToInt(FcMath.AboveSea(state.position.y) * FEET) + "FT");
                    }
                    break;
                case "DRNG":
                    lines.Add("          DRNG" + tag);
                    lines.Add("");
                    lines.Add("    X      FT     LNG");
                    lines.Add("    Y      FT     LFT");
                    break;
                case "BULL":
                    lines.Add("       BULLSEYE");
                    lines.Add("       BULL 1");
                    break;
                case "WPT":
                    lines.Add("           WPT");
                    break;
                case "HMCS":
                    if (sub == 0)
                    {
                        lines.Add("      HMCS DISPLAY" + tag);
                        lines.Add("  HUD BLNK");
                        lines.Add("  CKPT BLNK");
                        lines.Add("  DECLUTTER  LVL1");
                    }
                    else
                    {
                        lines.Add("       HMCS ALIGN" + tag);
                        lines.Add("  COURSE    UPLKRST");
                        lines.Add("  AZ/EL");
                        lines.Add("  ROLL");
                        lines.Add("  UPLK");
                    }
                    break;
                case "HARM":
                    table.Clear();
                    foreach (FcThreat t in FcThreats.Threats)
                        if (table.Count < 5 && !table.Contains(t.symbol)) table.Add(t.symbol);
                    while (table.Count < 5) table.Add("");
                    lines.Add(" HARM TBL1      T1 " + table[0]);
                    lines.Add("                T2 " + table[1]);
                    lines.Add("                T3 " + table[2]);
                    lines.Add("                T4 " + table[3]);
                    lines.Add(" SEQ=MN1        T5 " + table[4]);
                    break;
                case "FACK":
                    lines.Add("       F-ACK" + tag);
                    lines.Add("");
                    for (int f = 0; f < 3 && f < av.listed.Count; f++) lines.Add(" " + av.listed[f]);
                    break;
            }
        }
    }
}

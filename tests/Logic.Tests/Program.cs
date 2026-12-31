using System;
using System.Collections.Generic;
using System.Linq;
using GhpcDestruction.Logic;

static class Program
{
    static int _fail, _pass;
    static void Check(bool ok, string what) { if (ok) _pass++; else { _fail++; Console.WriteLine("FAIL  " + what); } }
    static bool Near(double a, double b, double tol) => Math.Abs(a - b) <= tol;

    static int Main()
    {
        Wounds(); Hits(); Blasts(); Frags(); Rams(); Vertices(); Meshes(); GearAndTubes(); Flight(); RoadWheelsAndTyres();
        Console.WriteLine($"{_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static void RoadWheelsAndTyres()
    {
        // Road wheel of a tank and wheel of a truck, 155 mm shell beside them, which the game counts as 20 kg of TNT.
        WheelHit Tank(double d, double cover = 0, double luck = 0.5) => Wheels.Blast(0.31, 0.4, false, 20, d, 0.95, cover, false, luck, 0.5);
        WheelHit Truck(double d, double cover = 0, double luck = 0.5, double splinter = 0.5) => Wheels.Blast(0.6, 0.35, true, 20, d, 0.95, cover, false, luck, splinter);
        double kg = Wheels.MassKg(0.31, 0.4, false); Check(kg > 120 && kg < 220, "a road wheel weighs as much as a real one, got " + kg);
        kg = Wheels.MassKg(0.6, 0.35, true); Check(kg > 90 && kg < 180, "so does a truck wheel, got " + kg);
        Check(Tank(1).Harm == WheelHarm.Off && Tank(1.2).Harm == WheelHarm.Off, "a heavy shell right beside a tank takes a road wheel off");
        Check(Tank(2.3).Harm == WheelHarm.Scarred && Tank(9).Harm == WheelHarm.None, "further away it is only damaged, then nothing");
        Check(Truck(2).Harm == WheelHarm.Off && Truck(4).Harm == WheelHarm.Torn && Truck(8).Harm == WheelHarm.Flat, "a truck wheel comes off, is torn or goes flat with the distance");
        Check(Truck(20, 0, 0.5, 0.95).Harm == WheelHarm.None && Truck(40).Harm == WheelHarm.None, "far away the tyre is lucky");
        Check(Tank(1.5, 1).Harm != WheelHarm.Off && Truck(8, 1).Harm == WheelHarm.None, "the hull shields the other side");
        for (double d = 0.2, last = 99; d < 20; d += 0.2) { double s = Truck(d).Strength; if (Truck(d).Harm == WheelHarm.None) break; Check(s <= last + 1e-9, "never worse further away"); last = s; }
        Check(Wheels.Blast(0.31, 0.4, false, 0.05, 0, 1, 0, false, 0.5, 0.5).Harm != WheelHarm.Off, "a 30 mm shell does not break a road wheel off");
        Check(Wheels.Blast(0.31, 0.4, false, 1.8, 0, 1, 0, true, 0.5, 0.5).Harm == WheelHarm.Off, "a missile on the wheel does");
        Check(Wheels.Blast(0.31, 0.4, false, 7, 1, 1, 0, false, 0.5, 0.5, 0).Harm == WheelHarm.None, "no damage at power 0");
        Check(Wheels.Round(true, 0.0038, false, 0.5).Harm == WheelHarm.None && Wheels.Round(true, 0.0038, false, 0.1).Harm == WheelHarm.Flat, "a rifle bullet sometimes flattens a tyre");
        Check(Wheels.Round(true, 0.015, false, 0.9).Harm == WheelHarm.Flat && Wheels.Round(false, 0.015, false, 0.1).Harm == WheelHarm.None, "30 mm always does, and only holes a road wheel");
        Check(Wheels.Round(false, 0.05, false, 0.2).Harm == WheelHarm.Off && Wheels.Round(false, 0.06, true, 0.2).Harm == WheelHarm.None, "a solid 100 mm shell breaks a road wheel, a jet does not");
        double r = 0.58, rim = Wheels.RimM(r, true), flat = Wheels.StandsM(r, WheelHarm.Flat);
        Check(r > flat && flat > Wheels.StandsM(r, WheelHarm.Torn) && Wheels.StandsM(r, WheelHarm.Torn) > rim && rim > Wheels.StandsM(r, WheelHarm.Off), "each step stands lower");
        double lowest = 0, widest = 0; bool rimMoved = false, topMoved = false;
        for (int i = 0; i < 360; i++) for (double q = 0.2; q <= r; q += 0.02)
            {
                double x = 0.17, y = q * Math.Cos(i * Math.PI / 180), z = q * Math.Sin(i * Math.PI / 180); double y0 = y; bool moved = Wheels.Sag(ref x, ref y, ref z, r, flat);
                if (moved && q <= rim) rimMoved = true; if (moved && y0 < 0) topMoved = true; lowest = Math.Max(lowest, y); widest = Math.Max(widest, x);
            }
        Check(lowest <= flat + 1e-6 && !rimMoved && !topMoved, "a flat tyre rests on the ground, the rim and the top keep their shape, lowest " + lowest);
        Check(widest > 0.19 && widest < 0.28, "and it bulges to the sides, got " + widest);
        double gone = 0, more = 0; for (int i = 0; i < 360; i++) { gone += Wheels.Bite(i * Math.PI / 180, 7, 0.4) / 360; more += Wheels.Bite(i * Math.PI / 180, 7, 1) / 360; }
        Check(gone > 0.02 && gone < 0.3 && more > gone && more < 0.6, $"rubber goes in bites, more after a harder hit: {gone:0.00} and {more:0.00}");
        Check(Near(Wheels.Turn(3 * Math.PI / 2), -Math.PI / 2, 1e-9) && Wheels.InTear(6.2, 0, 0.8, 0.5, 0, 3) && !Wheels.InTear(3.1, 0, 0.8, 0.5, 0, 3), "a tear wraps around the wheel");
        Check(Wheels.CanDrive(4, 2, 1) && !Wheels.CanDrive(4, 3, 0) && !Wheels.CanDrive(3, 1, 1) && Wheels.CanDrive(3, 1, 0) && !Wheels.CanDrive(2, 1, 0), "a BTR drives on without a wheel, a jeep does not");
        Check(Near(Wheels.Distance(new V3(2, 0, 0), default, new V3(1, 0, 0), 0.5, 0.4), 1.8, 1e-9) && Wheels.Distance(new V3(0.1, 0.3, 0), default, new V3(1, 0, 0), 0.5, 0.4) == 0, "distance to a wheel");
        Check(Wheels.TrackGapM(0, 0.5) < 0.4 && Wheels.TrackGapM(20, 0.5) > 0.8 && Wheels.TrackGapM(500, 1) <= 1.5 && Wheels.TrackGapM(0, 0) >= 0.3, "a round takes some links out of a track, a heavy shell about a metre");
        Check(Wheels.TrackKg(1, 0.6) > 90 && Wheels.TrackKg(1, 0.6) < 150 && Wheels.TrackKg(1, 0.38) < 80, "a metre of track weighs as much as a real one");
        Check(Wheels.TrackSpeed(20, 0.5) > Wheels.TrackSpeed(0, 0.5) && Wheels.TrackSpeed(500, 1) <= 6, "a piece of track does not fly far");
    }

    static void Flight()
    {
        Check(FreeFlight.Zoom(60, 1, 0.1, 120) < 60 && FreeFlight.Zoom(60, -1, 0.1, 120) > 60, "scrolling up zooms in, down zooms out");
        Check(Near(FreeFlight.Zoom(FreeFlight.Zoom(60, 5, 0.1, 120), -5, 0.1, 120), 60, 1e-9), "as many clicks back give the same view");
        Check(FreeFlight.Zoom(60, 500, 0.1, 120) == 0.1 && FreeFlight.Zoom(60, -500, 0.1, 120) == 120, "a wild spin stays inside the range");
        Check(FreeFlight.Zoom(60, 0, 0.1, 120) == 60 && FreeFlight.Speed(10, 0, 0.1, 500) == 10, "no scrolling changes nothing");
        Check(FreeFlight.Speed(10, 1, 0.1, 500) > 10 && FreeFlight.Speed(10, 99, 0.1, 500) == 500 && FreeFlight.Speed(10, -99, 0.1, 500) == 0.1, "the speed follows the wheel inside its range");
        Check(FreeFlight.Fast(10, 8, 500) == 80 && FreeFlight.Fast(100, 8, 500) == 500, "Shift multiplies the speed up to the limit of the game");
        Check(FreeFlight.Fast(500, 1, 500) == 500 && FreeFlight.Fast(10, 1, 500) == 10, "Shift never slows down");
    }

    static readonly V3 In = new V3(0, 0, 1);

    static void Wounds()
    {
        var p = new PlateWounds();
        Check(p.Remaining(default, In, 0.01, 0.1) == 1, "undamaged plate is whole");
        p.Add(new Wound(default, In, 0.025, 0.11, 0.05, 0.12));
        Check(p.Remaining(default, In, 0.012, 0.1) < 0.001, "second dart through the same hole meets nothing");
        Check(Near(p.Remaining(new V3(0.2, 0, 0), In, 0.012, 0.1), 1, 1e-9), "20 cm away the plate is untouched");
        double edge = p.Remaining(new V3(0.025, 0, 0), In, 0.012, 0.1);
        Check(edge > 0.2 && edge < 0.8, "clipping the edge helps partly, got " + edge);
        double weak = p.Remaining(new V3(0.042, 0, 0), In, 0.001, 0.1);
        Check(Near(weak, 0.88, 0.02), "weakened zone loses 12 percent, got " + weak);
        double oblique = p.Remaining(default, new V3(1, 0, 1), 0.001, 0.1414);
        Check(oblique > 0.5 && oblique < 0.9, "a 45 degree shot leaves the channel early, got " + oblique);
        var crater = new PlateWounds();
        crater.Add(new Wound(default, In, 0.025, 0.045, 0.05, 0.05));
        double left = crater.Remaining(default, In, 0.01, 0.1);
        Check(left > 0.5 && left < 0.58, "half deep crater leaves about half, got " + left);
        crater.Add(new Wound(default, In, 0.025, 0.045, 0.05, 0.05));
        Check(crater.Remaining(default, In, 0.01, 0.1) < left, "a second crater in the same spot adds up");
        // Reverse side: the hole also exists for spall that comes out.
        Check(p.Remaining(new V3(0, 0, 0.1), new V3(0, 0, -1), 0.001, 0.1) < 0.001, "a hole works both ways");
        var breach = new PlateWounds(); breach.Add(new Wound(default, In, 0.3, 0.03, 0.4, 0.5));
        Check(breach.Remaining(default, new V3(1.5, 0, 1), 0.01, 0.03 * Math.Sqrt(3.25)) < 0.02, "a wide breach also lets an oblique shot through");
        var many = new PlateWounds();
        for (int i = 0; i < 500; i++) many.Add(new Wound(new V3(i, 0, 0), In, 0.001 + i * 1e-5, 0.01, 0, 0));
        Check(many.Count == PlateWounds.Max && many[many.Count - 1].Radius > 0.005, "bounded, keeps the largest");
    }

    static void Hits()
    {
        Check(Near(Ballistics.HoleGrowth(Penetrator.LongRod, 1500), 1.95, 0.1), "long rod hole about twice the rod at 1.5 km/s");
        Check(Ballistics.HoleRadius(Penetrator.Jet, 0.06, 125, 8000) < 0.02, "a jet hole is narrow");
        Check(Ballistics.KindOf("Abrams special armor gen 1 hull front") == ArmorKind.Composite && Ballistics.KindOf("RU generic HHS") == ArmorKind.HardSteel
            && Ballistics.KindOf("Aluminum 5083") == ArmorKind.Aluminium && Ballistics.KindOf(null) == ArmorKind.Steel && Ballistics.KindOf("RU cast armor") == ArmorKind.Steel, "armour kinds");
        var stop = Ballistics.Hit(default, In, Penetrator.LongRod, ArmorKind.Composite, 0.012, 105, 1400, 400, 500, 0.6);
        Check(stop.Depth > 0.4 && stop.Depth < 0.6 && stop.WeakRadius > 0.1 && stop.WeakLoss > 0.2, "a stopped dart ruins composite around the hit");
        var plate = new PlateWounds(); plate.Add(stop);
        double second = 500 * plate.Remaining(default, In, 0.012, 0.6);
        Check(second < 400, "the next dart in the same place gets through, needs " + second);
        double beside = 500 * plate.Remaining(new V3(0.08, 0, 0), In, 0.012, 0.6);
        Check(beside > 300 && beside < 450, "8 cm beside it the array is weakened, needs " + beside);
        var steel = new PlateWounds(); steel.Add(Ballistics.Hit(default, In, Penetrator.LongRod, ArmorKind.Steel, 0.012, 105, 1400, 90, 100, 0.1));
        Check(steel.Remaining(new V3(0.08, 0, 0), In, 0.012, 0.1) > 0.999, "8 cm beside a hit in steel nothing changed");
    }

    static void Blasts()
    {
        Check(Near(Blast.ContactBreachMm(1.46), 20, 0.01), "100 mm HE breaches 20 mm");
        Check(Near(Blast.ContactBreachMm(20), 48, 1), "155 mm HE breaches about 48 mm");
        Check(Blast.OnPlate(20, 0, 1, 30).Effect == BlastEffect.Breach, "155 on a 30 mm deck breaches");
        Check(Blast.OnPlate(20, 0, 1, 100).Effect == BlastEffect.Dent, "155 on a 100 mm front only dents");
        Check(Blast.OnPlate(20, 0, 1, 300).Effect == BlastEffect.None, "155 on 300 mm does nothing lasting");
        Check(Blast.OnPlate(20, 3, 1, 30).Effect == BlastEffect.None, "blast alone at 3 m does not break a deck");
        Check(Blast.OnPlate(20, 1.2, 1, 5).Effect == BlastEffect.Breach, "at 1.2 m it does tear a 5 mm fender");
        Check(Blast.OnPlate(1.46, 0, 1, 80).Effect != BlastEffect.Breach, "100 mm HE does not breach a T-55 side");
        var small = Blast.OnPlate(0.05, 0, 1, 20); Check(small.Effect != BlastEffect.Breach && small.Depth < 0.005 && small.Loss < 0.05, "30 mm HE leaves no more than a mark on 20 mm");
        Check(Blast.OnPlate(120, 0, 1, 80).Effect == BlastEffect.Breach, "a MK82 on the roof breaches 80 mm");
        var a = Blast.OnPlate(20, 0, 1, 40); var b = Blast.OnPlate(20, 0, 1, 10);
        Check(b.Radius > a.Radius && a.Radius > 0.25 && b.Radius <= 0.6, "thinner plate tears wider " + a.Radius + " " + b.Radius);
        Check(Blast.OnPlate(3.9, 0, 1, 40, true).Overmatch > Blast.OnPlate(3.9, 0, 1, 40).Overmatch, "squash heads break more plate");
        Check(Blast.VentedTnt(20, 0.3, 0) < 5.1 && Blast.VentedTnt(20, 0.3, 0) > 0.5, "part of the blast vents in " + Blast.VentedTnt(20, 0.3, 0));
        double last = 2; for (double d = 0; d < 4; d += 0.1) { double f = Blast.Falloff(d, 5); Check(f < last, "falloff is monotonous"); last = f; }
        Check(Blast.BreachFragments(500, 9) <= 36, "fragment count is bounded");
    }

    static void Frags()
    {
        Check(Fragments.MaxPenMm(20) > 30 && Fragments.MaxPenMm(20) < 45, "155 mm fragments go through APC sides, not tank sides: " + Fragments.MaxPenMm(20));
        Check(Fragments.MaxPenMm(0.05) == 0, "autocannon shells throw no heavy fragments");
        double near = Fragments.OnTarget(20, 3, 12), far = Fragments.OnTarget(20, 20, 12);
        Check(near > 15 && near < 60, "3 m: a few dozen strikes, got " + near);
        Check(far > 0.3 && far < 4, "20 m: a few strikes, got " + far);
        Check(Fragments.OnTarget(20, 60, 12) == 0, "60 m: none");
        Check(Fragments.PenMm(20, 5, 0) < Fragments.PenMm(20, 5, 1), "heavy ones are rare and strong");
    }

    static void Rams()
    {
        var push = Ram.Of(1.5, 33000, 33000);
        Check(push.External(0) == 0 && push.Crew() == 0, "pushing does nothing");
        var bmp = Ram.Of(8, 13200, 33000); var t55 = Ram.Of(8, 33000, 13200);
        Check(bmp.External(0) > 2 * t55.External(0), "the light vehicle suffers most " + bmp.External(0) + " " + t55.External(0));
        Check(bmp.External(0) > 0.5, "8 m/s against a tank breaks the BMP track");
        Check(bmp.External(3) == 0, "3 m from the impact nothing breaks");
        Check(Ram.Of(6, 55000, 7000).External(0) < 0.15, "an M1 hardly notices a BTR");
        var hard = Ram.Of(16, 55000, 55000);
        Check(hard.External(0) > 0.99 && hard.Crew() > 0.1 && hard.Crew() < 0.5, "two M1 head on at 58 km/h: tracks gone, crew hurt " + hard.Crew());
        Check(hard.DentDepthM(100) < hard.DentDepthM(10) && hard.DentDepthM(10) <= 0.22, "thick plate dents less");
        Check(hard.PlateLoss(100) == 0 && hard.PlateLoss(10) > 0, "only thin plate cracks");
    }

    static void Vertices()
    {
        // Two streams: float position, packed normal, half uv, byte colour; bones apart.
        var fields = new[] { new VertexField(0, 0, 3, 0, 0), new VertexField(1, 3, 4, 0, 12), new VertexField(4, 1, 2, 0, 16), new VertexField(3, 2, 4, 0, 20), new VertexField(12, 4, 2, 1, 0), new VertexField(13, 6, 4, 1, 4) };
        var d = new VertexData(fields, new[] { 24, 8 }, new[] { new byte[48], new byte[16] }, 2);
        for (int v = 0; v < 2; v++)
        {
            d.SetV(fields[0], v, new V3(v * 2 - 0.5, 3, -7.25)); d.SetV(fields[1], v, v == 0 ? new V3(1, 0, 0) : new V3(0, 1, 0));
            d.Set(fields[2], v, 0, v * 0.5); d.Set(fields[2], v, 1, -1.75); d.Set(fields[3], v, 0, v); d.Set(fields[4], v, 0, 0.75); d.Set(fields[4], v, 1, 0.25);
            for (int c = 0; c < 4; c++) d.Streams[1][v * 8 + 4 + c] = (byte)(v * 10 + c);
        }
        Check(d.GetV(fields[0], 1).X == 1.5 && d.GetV(fields[0], 0).Z == -7.25 && Near(d.Get(fields[4], 1, 0), 0.75, 1e-4) && d.Get(fields[2], 0, 1) == -1.75, "vertex formats read back what was written");
        int m = d.Middle(0, 1);
        Check(m == 2 && d.Count == 3 && d.GetV(fields[0], m).X == 0.5 && d.Get(fields[2], m, 0) == 0.25, "a middle vertex lies halfway in space and texture");
        Check(Near(d.GetV(fields[1], m).Length, 1, 0.02) && Near(d.Get(fields[1], m, 0), 0.707, 0.01), "its normal keeps unit length");
        Check(d.Get(fields[5], m, 2) == 2 && Near(d.Get(fields[4], m, 0), 0.75, 1e-4) && Near(d.Get(fields[3], m, 0), 0.5, 0.01), "it hangs on the bones of its first parent");
        for (int i = 0; i < 2000; i++) d.Copy(1);
        Check(d.Count == 2003 && d.GetV(fields[0], 2002).X == 1.5 && d.GetV(fields[0], 0).X == -0.5, "the buffers grow without losing data");
        bool halves = true; foreach (double x in new[] { 0, 1, -1, 0.333, 1234.5, 0.00002, -0.0001, 65000 }) { d.Set(fields[2], 0, 0, x); halves &= Near(d.Get(fields[2], 0, 0), x, Math.Abs(x) * 0.001 + 1e-7); }
        Check(halves, "half precision keeps about three digits");
        bool thrown = false; try { new VertexData(fields, new[] { 24, 8 }, new[] { new byte[40], new byte[16] }, 2); } catch (ArgumentException) { thrown = true; }
        Check(thrown, "a buffer that is too short is refused");
    }

    /// <summary>Flat plate of 2 x 2 m with 0.5 m quads, with every quad having its own vertices (a UV seam everywhere).</summary>

    /// <summary>Names, pictures and sizes as they occur in the game.</summary>
    static void GearAndTubes()
    {
        foreach (var (name, mat, shader, kind) in new[] {
            ("us_20L_water", "20L_canister", "Standard (FLIR)", GearKind.Can), ("wp_can", "20L_canister", "Standard (FLIR)", GearKind.Can), ("lp_bucket", "natocommon", "GHPC/VehicleShader", GearKind.Can), ("thermos (2)", "MREs", "GHPC/VehicleShader", GearKind.Can), ("lp_toob", "natocommon", "GHPC/VehicleShader", GearKind.Can), ("a bunch of fuel", "20L_canister", "Standard (FLIR)", GearKind.Can),
            ("MRE_2_stack (3)", "MREs", "GHPC/VehicleShader", GearKind.Crate), ("a bunch of ammo", "PactAmmoCrates", "Standard", GearKind.Crate), ("lp_alice_body001", "natocommon", "GHPC/VehicleShader", GearKind.Soft), ("lp_softroll002", "natocommon", "GHPC/VehicleShader", GearKind.Soft), ("lp_mat", "natocommon", "GHPC/VehicleShader", GearKind.Soft), ("rolled tarp", "SovCommon", "Standard (FLIR)", GearKind.Soft), ("lp_canvas_a", "SovCommon", "Standard (FLIR)", GearKind.Soft), ("luggage", "natocommon", "GHPC/VehicleShader", GearKind.Soft), ("camo_rear", "RuLuggage", "Standard (FLIR)", GearKind.Soft), ("nato_camonet_curled", "nato_camonet", "Standard", GearKind.Soft),
            ("lp_nva_chock001", "SovCommon", "Standard (FLIR)", GearKind.Tool), ("equipment", "SovCommon", "Standard (FLIR)", GearKind.Tool), ("tools001", "de_common", "Standard", GearKind.Tool), ("M1A0 sparewheel_roof", "M1A0", "GHPC/VehicleShader", GearKind.Tool),
            ("lp_R123", "SovCommon", "Standard (FLIR)", GearKind.Antenna), ("strapped_VRC", "natocommon", "GHPC/VehicleShader", GearKind.Antenna), ("sem_25", "de_common", "Standard", GearKind.Antenna),
            ("t72m hull net", "MKT2", "CamoNet", GearKind.Net), ("1A3  gun net", "LCSS olive", "CamoNet", GearKind.Net),
            ("M1IP_turret", "IPM1", "GHPC/VehicleShader", GearKind.None), ("T72M1_hull", "T72A vehicle shader", "GHPC/VehicleShader", GearKind.None), ("hull", "BMP2", "GHPC/VehicleShader", GearKind.None), ("lp_hull002", "BTR60PB", "GHPC/VehicleShader", GearKind.None), ("nsv_mount", "NSV_mount", "Standard (FLIR)", GearKind.None), ("50cal ammo box", "M2HB_new", "Standard", GearKind.None), ("lp_jacket", "NVA motoschutz", "GHPC/UniformShader", GearKind.None), ("lp_helmet", "BDU83", "GHPC/UniformShader", GearKind.None), ("roundels_72M1", "DDR emblem", "ghpc_roundel", GearKind.None), ("lp_headlamp002", "SovCommon", "Standard (FLIR)", GearKind.None), ("hull ammo rack", "Default-Material", "Standard", GearKind.None), ("M48", "M2HB_new", "Standard", GearKind.None) })
            Check(Gear.KindOf(name, mat, shader) == kind, $"{name} is {Gear.KindOf(name, mat, shader)}, should be {kind}");
            Check(Gear.IsCanvas(0.24, 0.45) && Gear.IsCanvas(0.3, 0.72) && Gear.IsCanvas(1.85, 0.45) && !Gear.IsCanvas(0.3, 0.15) && !Gear.IsCanvas(0.05, 0.3), "rolls of canvas are told apart from boxes and the log");
            Check(Gear.HasCanvas("SovCommon (Instance)") && !Gear.HasCanvas("natocommon"), "only the Soviet picture is known");
            {
                V3 a = new V3(0, 0, 0), b = new V3(1, 0, 0), c = new V3(0, 1, 0);
                Check(Math.Abs(V3.ToTriangle(new V3(0.2, 0.2, 0.3), a, b, c) - 0.3) < 1e-9, "distance to a face"); Check(Math.Abs(V3.ToTriangle(new V3(0.5, -0.4, 0), a, b, c) - 0.4) < 1e-9, "to an edge");
                Check(Math.Abs(V3.ToTriangle(new V3(1.3, 0, 0.4), a, b, c) - 0.5) < 1e-9, "to a corner"); Check(Math.Abs(V3.ToTriangle(new V3(1, 1, 0), a, b, c) - Math.Sqrt(0.5)) < 1e-9, "to the long edge");
                Check(!double.IsNaN(V3.ToTriangle(new V3(1, 1, 0), a, a, a)), "a triangle without surface");
            }
            Check(Gear.KindOf("Rear Fuel tank", "T72_interior", "GHPC/VehicleShader") == GearKind.None, "what is inside the tank is no loose gear");
            {
                // The same roll of canvas on a tank that faces north, and on one that stands at 40 degrees.
                TightBox Roll(double degrees) { var b = new TightBox(); double a = degrees * Math.PI / 180; foreach (double x in new[] { -0.8, 0.8 }) foreach (double y in new[] { 0, 0.3 }) foreach (double z in new[] { -0.15, 0.15 }) b.Add(new V3(1350 + x * Math.Cos(a) - z * Math.Sin(a), 30 + y, 290 + x * Math.Sin(a) + z * Math.Cos(a))); return b; }
                var north = Roll(0); var turned = Roll(40); double Kg(TightBox b) => Gear.MassKg(GearKind.Soft, b.Size.X, b.Size.Y, b.Size.Z);
                Check(Math.Abs(north.Size.X * north.Size.Z - 0.48) < 1e-6 && Math.Abs(turned.Size.X * turned.Size.Z - 0.48) < 1e-6, "an item is as big whichever way the vehicle faces");
                Check(Math.Abs(Kg(north) - Kg(turned)) < 0.01, "and weighs the same");
                Check(Math.Abs(Math.Max(north.Seen(new V3(0, 0, 1)), 0) - 0.48) < 1e-6 && Math.Abs(turned.Seen(new V3(-Math.Sin(40 * Math.PI / 180), 0, Math.Cos(40 * Math.PI / 180))) - 0.48) < 1e-6, "and shows the same side to an explosion");
                var none = new TightBox(); Check(none.Size.Length == 0 && none.Seen(new V3(0, 1, 0)) == 0, "an empty box has no size");
            }
        Check(Gear.OfMaterial("SovCommon (Instance)") == GearKind.Tool && Gear.OfMaterial("BMP2") == GearKind.None, "tools that belong to a hull are found by their picture");

        double can = Gear.MassKg(GearKind.Can, 0.18, 0.47, 0.35); Check(can > 8 && can < 25, $"a jerry can weighs {can:0.0} kg");
        const double shell = 20; GearHit At(GearKind k, double d, bool covered = false, double luck = 0.5) => Gear.Blast(k, shell, d, k == GearKind.Soft ? 0.4 : 0.16, k == GearKind.Soft ? 20 : 15, covered ? 1 : 0, false, luck);
        Check(At(GearKind.Can, 3).Speed > 5 && At(GearKind.Can, 3).Speed < 16, $"155 mm at 3 m throws a can off with {At(GearKind.Can, 3).Speed:0.0} m/s");
        Check(At(GearKind.Can, 20).Speed == 0 && At(GearKind.Soft, 20).Speed == 0, "at 20 m everything stays on");
        Check(At(GearKind.Can, 8).Holes > 0 && At(GearKind.Can, 8, true).Holes == 0, "splinters do not go through the tank");
        Check(At(GearKind.Can, 4, true).Speed < At(GearKind.Can, 4).Speed, "the far side suffers less");
        Check(At(GearKind.Can, 0.2).Gone && !At(GearKind.Can, 2).Gone, "in the middle of the explosion nothing is left");
        Check(!Gear.Blast(GearKind.Can, 0.06, 1.2, 0.16, 15, 0, false, 0.5).Any || Gear.Blast(GearKind.Can, 0.06, 1.2, 0.16, 15, 0, false, 0.5).Speed == 0, "a 30 mm shell does not clear the deck");
        double Push(double cover) => Gear.Blast(GearKind.Can, shell, 3, 0.16, 15, cover, false, 0.5).Speed;
        Check(Push(0) > Push(0.5) && Push(0.5) > Push(1), "cover takes away part of the push");
        Check(Gear.Blast(GearKind.Can, shell, 3, 0.16, 15, 1, false, 0.5).Holes == 0, "no splinters behind the hull");
        Check(Gear.BallM(shell) > 1 && Gear.BallM(shell) < 1.5 && Gear.BallM(0.06) < 0.25, "only a big shell reaches over the edge of the hull");
        Check(Gear.Blast(GearKind.Net, shell, 9, 5, 5, 0, false, 0.5).Holes > 10 && Gear.Blast(GearKind.Net, shell, 40, 5, 5, 0, false, 0.5).Holes == 0, "splinters tear a net at 9 m, not at 40 m");
        Check(Enumerable.Range(4, 40).All(i => Gear.PeakBar(shell, i * 0.25) > Gear.PeakBar(shell, i * 0.25 + 0.25)), "pressure falls with the distance");
        Check(Gear.PeakBar(shell, 2.5) > Gear.NetBar && Gear.PeakBar(shell, 6) < Gear.NetBar, "a net within a few metres of a 155 is gone");

        var lo = new V3(1, 0, 0); var hi = new V3(2, 1, 1);
        Check(Gear.Crosses(new V3(0, 0.5, 0.5), new V3(1, 0, 0), 10, lo, hi, out double enter, out double leave) && Near(enter, 1, 1e-9) && Near(leave, 2, 1e-9), "a flight goes in and out of a box");
        Check(Gear.Crosses(new V3(1.5, 0.5, 0.5), new V3(1, 0, 0), 0.2, lo, hi, out enter, out leave) && enter == 0 && Near(leave, 0.2, 1e-9), "a flight that starts and stops inside a box");
        Check(!Gear.Crosses(new V3(0, 0.5, 0.5), new V3(1, 0, 0), 0.9, lo, hi, out _, out _) && !Gear.Crosses(new V3(0, 0.5, 0.5), new V3(-1, 0, 0), 9, lo, hi, out _, out _) && !Gear.Crosses(new V3(0, 1.5, 0.5), new V3(1, 0, 0), 9, lo, hi, out _, out _), "a box that is too far, behind or beside the flight does not count");
        var slant = new V3(1, 1, 0).Unit; Check(Gear.Crosses(new V3(0.5, -0.5, 0.5), slant, 9, lo, hi, out enter, out leave) && Near(enter, 0.5 * Math.Sqrt(2), 1e-9) && Near(leave, 1.5 * Math.Sqrt(2), 1e-9), "a slanting flight");
        Check(Gear.DustM(GearKind.Soft, 0.015) > 1.2 && Gear.DustM(GearKind.Soft, 0.05) < 2.5 && Gear.DustM(GearKind.Soft, 0.0065) < Gear.DustM(GearKind.Soft, 0.015) && Gear.DustM(GearKind.Can, 0.015) < 1 && Gear.DustM(GearKind.Antenna, 0.015) == 0, "a bag gives more dust than a can");
        double Kick(double r, double kg) => 25 * r * r / 0.000225 / kg;
        Check(!Gear.KnockedOff(GearKind.Soft, Kick(0.021, 22)) && Gear.KnockedOff(GearKind.Can, Kick(0.021, 12)) && Gear.KnockedOff(GearKind.Soft, Kick(0.0625, 22)), "a dart leaves a rucksack where it is; a jerry can goes, and so does a rucksack hit by a whole shell");
        Check(Gear.Shreds(GearKind.Net, 0.015) > 12 && Gear.Shreds(GearKind.Soft, 0.05) < 30 && Gear.Shreds(GearKind.Tool, 0.015) == 0, "canvas and nets give shreds, steel does not");

        var tube = new Tube(new V3(0, 2, 1), new V3(0, 0, 1), 5, 125);
        double near = tube.Distance(new V3(0.6, 2, 4), out double s); Check(Near(s, 3, 1e-9) && near < 0.6 && near > 0.4, "distance to the tube");
        Check(tube.BlastShare(shell, 0) > 1.5 && tube.BlastShare(shell, 1.0) is double one && one > 0.05 && one < 1 && tube.BlastShare(shell, 3) == 0, $"a 155 breaks the tube on contact, hurts it at 1 m ({tube.BlastShare(shell, 1.0):0.00}) and not at 3 m");
        Check(tube.BlastShare(0.06, 0) < 0.5 && new Tube(default, In, 2, 30).BlastShare(1.5, 0) >= 1, "a 30 mm shell does not bend a tank gun; a 100 mm shell ruins an autocannon");
        var kink = new Kink(tube, 2, new V3(1, 0, 0.3), 0.15, 0.4); V3 Bent(V3 p) { var n = new V3(1, 0, 0); kink.Apply(ref p, ref n); return p; }
        Check((Bent(new V3(0.1, 2, 2)) - new V3(0.1, 2, 2)).Length < 1e-9, "before the kink nothing moves");
        Check(Enumerable.Range(0, 500).All(i => (Bent(tube.Point(i * 0.01)) - Bent(tube.Point(i * 0.01 + 0.01))).Length is double l && l > 0.0098 && l < 0.0102), "the tube keeps its length");
        var tip = Bent(tube.Point(5)) - tube.Point(5); Check(tip.X > 0.4 && tip.X < 0.5 && Math.Abs(tip.Y) < 1e-9, $"the muzzle goes where it was pushed: {tip.X:0.00} m");
        Check(Near((Bent(new V3(0.08, 2, 5)) - Bent(new V3(-0.08, 2, 5))).Length, 0.16, 1e-9), "past the kink the tube stays round");

        // A tube of 24 sides along Z, broken half way.
        var p0 = new List<V3>(); var n0 = new List<V3>(); var t0 = new List<int>(); const int sides = 24, rings = 41;
        for (int r = 0; r < rings; r++) for (int k = 0; k < sides; k++) { double a = k * 2 * Math.PI / sides; p0.Add(new V3(0.08 * Math.Cos(a), 0.08 * Math.Sin(a), r * 0.025 - 0.5)); n0.Add(new V3(Math.Cos(a), Math.Sin(a), 0)); }
        for (int r = 0; r + 1 < rings; r++) for (int k = 0; k < sides; k++) { int a = r * sides + k, b = r * sides + (k + 1) % sides; t0.AddRange(new[] { a, b, a + sides, b, b + sides, a + sides }); }
        var m = new MeshEdit(p0, n0, new[] { t0 }); double ends = OpenEdgeLength(m) / 2; int cut = m.Sever(In, 0.2, 0.05, 1234);
        double rim = m.Rim.Sum(e => (m.P[e.A] - m.P[e.B]).Length);
        Check(cut > 700 && m.Rim.Count >= sides && Near(OpenEdgeLength(m), ends + rim, 1e-6), $"a broken tube is open at the break only ({m.Rim.Count} edges)");
        Check(m.Rim.Max(e => m.P[e.A].Z) - m.Rim.Min(e => m.P[e.A].Z) > 0.03 && m.Rim.All(e => Math.Abs(m.P[e.A].Z) < 0.12), "the break is ragged");
        var fv = new List<V3>(); var fn = new List<V3>(); var fr = new List<int>(); var ft = new List<int>(); var fw = new List<int>();
        Check(m.Funnel(default, -In, 0.25, false, fv, fn, fr, ft, 0.03, fw) && fw.Count > 0 && fv.All(v => Math.Sqrt(v.X * v.X + v.Y * v.Y) < 0.081), "the broken end shows the bore, inside the tube");
    }

    static MeshEdit Plate(bool back = false)
    {
        var p = new List<V3>(); var n = new List<V3>(); var t = new List<int>();
        for (int layer = 0; layer < (back ? 2 : 1); layer++)
            for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++)
                {
                    double x = -1 + i * 0.5, y = -1 + j * 0.5, z = layer * 1.5; int k = p.Count;
                    p.Add(new V3(x, y, z)); p.Add(new V3(x, y + 0.5, z)); p.Add(new V3(x + 0.5, y + 0.5, z)); p.Add(new V3(x + 0.5, y, z));
                    for (int q = 0; q < 4; q++) n.Add(new V3(0, 0, layer == 0 ? -1 : 1));
                    t.AddRange(layer == 0 ? new[] { k, k + 1, k + 2, k, k + 2, k + 3 } : new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
                }
        return new MeshEdit(p, n, new[] { t });
    }

    static double Area(MeshEdit m)
    {
        double a = 0;
        foreach (var t in m.Tris) for (int i = 0; i < t.Count; i += 3) a += 0.5 * V3.Cross(m.P[t[i + 1]] - m.P[t[i]], m.P[t[i + 2]] - m.P[t[i]]).Length;
        return a;
    }

    /// <summary>Edges that are used by one triangle only, matched by position: a crack shows up as extra ones.</summary>
    static double OpenEdgeLength(MeshEdit m)
    {
        var d = new Dictionary<string, (int N, double L)>();
        string K(V3 v) => $"{Math.Round(v.X, 5)},{Math.Round(v.Y, 5)},{Math.Round(v.Z, 5)}";
        foreach (var t in m.Tris) for (int i = 0; i < t.Count; i += 3) for (int e = 0; e < 3; e++)
                {
                    V3 a = m.P[t[i + e]], b = m.P[t[i + (e + 1) % 3]]; string ka = K(a), kb = K(b);
                    string k = string.CompareOrdinal(ka, kb) < 0 ? ka + "|" + kb : kb + "|" + ka;
                    d.TryGetValue(k, out var v); d[k] = (v.N + 1, (a - b).Length);
                }
        return d.Values.Where(v => v.N == 1).Sum(v => v.L);
    }

    static void Meshes()
    {
        var m = Plate();
        Check(Near(OpenEdgeLength(m), 8, 1e-6), "plain plate: only the outline is open");
        m.Refine(new V3(0.1, 0.05, 0), 0.4, 0.04, 6, 8000);
        Check(Near(Area(m), 4, 1e-6), "refining keeps the area");
        Check(Near(OpenEdgeLength(m), 8, 1e-6), "refining leaves no cracks at seams, open " + OpenEdgeLength(m));
        Check(m.Tris[0].Count / 3 > 200, "refined " + m.Tris[0].Count / 3);
        Check(m.N.Count == m.P.Count && m.P.Count == m.OriginalCount + m.Added.Count, "vertex lists stay in step");
        bool flipped = false;
        foreach (var t in m.Tris) for (int i = 0; i < t.Count; i += 3) if (V3.Cross(m.P[t[i + 1]] - m.P[t[i]], m.P[t[i + 2]] - m.P[t[i]]).Z > 1e-9) flipped = true;
        Check(!flipped, "winding is kept in every split template");
        Check(m.Added.All(e => e.A < m.P.Count && e.B < m.P.Count) && m.Added.Select((e, i) => Math.Max(e.A, e.B) < m.OriginalCount + i).All(x => x), "parents always come before their midpoint");

        var before = new List<V3>(m.P);
        m.Dent(new V3(0.1, 0.05, 0), In, 0.35, 0.08, 7);
        m.UpdateNormals(before);
        Check(m.P.Max(p => p.Z) > 0.07 && m.P.Max(p => p.Z) < 0.1, "dent depth " + m.P.Max(p => p.Z));
        Check(Near(OpenEdgeLength(m), 8, 0.01), "denting leaves no cracks");
        Check(m.N.All(n => Near(n.Length, 1, 1e-6)) && m.N.Any(n => n.Z > -0.97), "normals follow the dent");

        var h = Plate(true);
        h.Refine(default, 0.45, 0.04, 6, 8000);
        double a0 = Area(h);
        int cut = h.Cut(default, In, 0.2, 0.03, 0.05, 99);
        double hole = a0 - Area(h);
        Check(cut > 20 && hole > 0.07 && hole < 0.17, "hole of 20 cm radius removes about 0.126 m2, got " + hole);
        Check(h.P.Where(p => p.Z > 1).All(p => Near(p.Z, 1.5, 1e-9)), "the wall behind stays untouched");
        // The wall behind the hole starts on the torn edge and never leaves the plate.
        var fv = new List<V3>(); var fn = new List<V3>(); var ft = new List<int>(); var fr = new List<int>();
        Check(h.Rim.Count > 12 && h.Funnel(default, In, 0.3, false, fv, fn, fr, ft), "hole has a closed rim, edges " + h.Rim.Count);
        double rimR = h.Rim.Max(e => Math.Sqrt(h.P[e.A].X * h.P[e.A].X + h.P[e.A].Y * h.P[e.A].Y));
        Check(fv.All(v => Math.Sqrt(v.X * v.X + v.Y * v.Y) <= rimR + 1e-9), "funnel is never wider than the hole");
        Check(fv.All(v => v.Z >= h.Rim.Min(e => h.P[e.A].Z) - 1e-9), "funnel never sticks out");
        Check(fr.Count == fv.Count && h.Rim.All(e => fr.Contains(e.A) && fr.Contains(e.B)), "every funnel vertex knows its rim vertex");
        var cv = new List<V3>(); var cn = new List<V3>(); var ct = new List<int>(); var cr = new List<int>();
        Check(h.Funnel(default, In, 0.3, true, cv, cn, cr, ct) && cv.Count == h.Rim.Count * 4 && cv.Max(v => v.Z) < 0.45 && ct.All(i => i < cv.Count), "a small hole gets a cone");
        Check(fv.Max(v => v.Z) < 0.45 && ft.All(i => i < fv.Count) && fn.Count == fv.Count, "funnel ends inside the vehicle");
        var wv = new List<V3>(); var wn = new List<V3>(); var wt = new List<int>(); var wr = new List<int>(); var ww = new List<int>();
        Check(h.Funnel(default, In, 0.3, false, wv, wn, wr, wt, 0.04, ww) && ww.Count == h.Rim.Count * 12 && ww.Concat(wt).All(i => i < wv.Count) && wt.Count == ft.Count, "thick plate shows its cut face in front of the funnel");
        Check(ww.Max(i => wv[i].Z) < wt.Max(i => wv[i].Z) - 0.1 && Near(wv.Max(v => v.Z), fv.Max(v => v.Z), 1e-9), "the cut face ends well before the funnel does");
        Check(h.Tris[0].Count > 0 && h.Tris[0].All(i => i < h.P.Count), "indices stay valid");
        // Darts: every hole has its own form, whatever the angle, and none of them opens a seam.
        var outward = new V3(0, 0, -1); var straight = new V3(0, 0, 1); var slanted = new V3(0.9, 0, 0.44);
        var forms = Enumerable.Range(1, 40).Select(i => Impact.Hole(outward, straight, 0.027, false, 0.04, false, (uint)i * 7919)).ToList();
        double Spread(IEnumerable<double> x) { var l = x.ToList(); return (l.Max() - l.Min()) / l.Average(); }
        Check(Spread(forms.Select(f => f.RadiusM)) > 0.2 && Spread(forms.Select(f => f.Lip)) > 0.8 && Spread(forms.Select(f => f.LipWidth)) > 0.25, "holes differ in size and lip");
        Check(forms.All(f => Enumerable.Range(0, 72).Select(k => f.Edge(k * Math.PI / 36)).All(e => e >= 0.62 && e <= 1.5)), "outline stays within bounds");
        Check(forms.Average(f => Spread(Enumerable.Range(0, 72).Select(k => f.Edge(k * Math.PI / 36)))) > 0.25, "outline is ragged, not a circle");
        Check(forms.All(f => Near(f.Edge(0), f.Edge(2 * Math.PI), 1e-6) && Near(f.Edge(-Math.PI), f.Edge(Math.PI), 1e-6)), "outline closes on itself");
        Check(Impact.Hole(outward, slanted, 0.027, false, 0.04, false, 5).Stretch > 2 && Math.Abs(Impact.Hole(outward, slanted, 0.027, false, 0.04, false, 5).Along.X) > 0.99, "a slanting hit is drawn out along its path");
        Check(Impact.Hole(outward, straight, 0.027, false, 0.005, false, 5).Lip < 0 && forms.All(f => f.Lip > 0), "thin sheet folds in, thick plate is pushed out");
        var slant = Impact.Crater(outward, slanted, 0.017, 0.02, 9); double half = slant.RadiusM * slant.Stretch * 0.6;
        Check(slant.ScoopM(0.6, half, 0) > slant.ScoopM(0.6, -half, 0) * 1.3 && slant.ScoopM(1, 0, slant.RadiusM) == 0, "a slanting hit that is stopped digs deepest at its far end");
        Check(Enumerable.Range(1, 60).All(i => { var c = Impact.Crater(outward, i % 2 == 0 ? slanted : straight, 0.017, 0.02, (uint)i * 104729); return Enumerable.Range(0, 200).All(k => { double q = k / 200.0, a = k * 0.7; double z = c.ScoopM(q, q * Math.Cos(a) * c.RadiusM * c.Stretch, q * Math.Sin(a) * c.RadiusM); return z >= 0 && z < 0.045; }); }), "a crater never comes out of the plate and stays within its depth");
        var torn = new TornMetal(64);
        double Step(byte[] p, int x0, int x1, bool across) => Enumerable.Range(0, 64).Average(k => Math.Abs(p[(across ? x0 * 64 + k : k * 64 + x0) * 4] - (double)p[(across ? x1 * 64 + k : k * 64 + x1) * 4]));
        Check(new[] { true, false }.All(d => Step(torn.Colour, 63, 0, d) < 2.5 * Step(torn.Colour, 20, 21, d) + 4), "the picture of torn metal repeats without a seam");
        Check(torn.Normal.Where((_, i) => i % 4 == 2).All(z => z > 128) && torn.Colour.Where((_, i) => i % 4 == 0).Max() - torn.Colour.Where((_, i) => i % 4 == 0).Min() > 60, "torn metal has relief and contrast");
        int same = 0;
        foreach (var (form, through, what) in new[] { (Impact.Hole(outward, straight, 0.027, false, 0.04, false, 77), 0.02, "hole"), (Impact.Hole(-outward, straight, 0.027, true, 0.04, false, 78), 0.02, "exit hole"), (Impact.Hole(outward, slanted, 0.027, false, 0.04, false, 79), 0.02, "slanting hole"), (Impact.Groove(outward, slanted, 0.014, 80), 0.0, "groove"), (Impact.Crater(outward, straight, 0.027, 0.02, 81), 0.0, "crater") })
        {
            // Off centre, across the seam of the test plate.
            var s = Plate(); var bare = new List<int>(); var all = s.Tris.Concat(new[] { bare }).ToList(); double whole = Area(s);
            s.Begin(s.P, s.N, all); s.BareMetal = bare; var old = new List<V3>(s.P);
            int gone = s.Strike(new V3(0.004, 0.003, 0), form, through, 0.008, 8000);
            foreach (var (x, y) in s.Added) old.Add((old[x] + old[y]) * 0.5);
            s.UpdateNormals(old);
            double open = OpenEdgeLength(s) - 8, round = 0;
            foreach (var (x, y) in s.Rim) round += (s.P[x] - s.P[y]).Length;
            Check(Near(open, round, 1e-6), $"{what}: only the hole itself is open ({open:0.0000} and {round:0.0000})");
            Check(through > 0 ? gone > 8 && s.Rim.Count > 10 : gone == 0, $"{what}: triangles removed {gone}, rim {s.Rim.Count}");
            Check(bare.Count > 0 && bare.All(i => i < s.P.Count) && s.Added.Count < 1500, $"{what}: bare metal {bare.Count / 3}, vertices added {s.Added.Count}");
            double high = -s.P.Min(p => p.Z), low = s.P.Max(p => p.Z);
            Check(form.In.Z > 0 ? high > 0.001 && high < 0.06 : low > 0.001 && low < 0.09, $"{what}: lip out {high * 1000:0} mm, in {low * 1000:0} mm");
            Check(s.N.All(n => Near(n.Length, 1, 1e-6)), $"{what}: normals stay unit length");
            if (through > 0) { double size = whole - Area(s); if (Near(size, Math.PI * 0.027 * 0.027, 1e-5)) same++; }
        }
        Check(same == 0, "no hole is a plain circle");
        // A hit in the middle of a triangle of metres wide, with no edge anywhere near.
        foreach (double size in new[] { 1.0, 6.0 })
        {
            var one = new MeshEdit(new List<V3> { new V3(-size, -size, 0), new V3(-size, size, 0), new V3(size, size, 0), new V3(size, -size, 0) }, Enumerable.Repeat(outward, 4).ToList(), new[] { new List<int> { 0, 1, 2, 0, 2, 3 } });
            double outline = OpenEdgeLength(one);
            int gone = one.Strike(new V3(-size * 0.35, size * 0.31, 0), Impact.Hole(outward, straight, 0.027, false, 0.04, false, 91), 0.02, 0.008, 8000);
            double rim = one.Rim.Sum(e => (one.P[e.A] - one.P[e.B]).Length);
            Check(gone > 8 && Near(OpenEdgeLength(one), outline + rim, 1e-6), $"hole in one large triangle of {size} m: removed {gone}, added {one.Added.Count}");
        }
        // No room left to refine: a hole may stay away, but it never takes a whole plate with it.
        foreach (int room in new[] { 0, 1, 3, 10, 30, 60, 100, 200, 400, 8000 })
        {
            var bare = new List<int>(); var full = new MeshEdit();
            full.Begin(new List<V3> { new V3(-1, -1, 0), new V3(-1, 1, 0), new V3(1, 1, 0), new V3(1, -1, 0) }, Enumerable.Repeat(outward, 4).ToList(), new[] { new List<int> { 0, 1, 2, 0, 2, 3 }, bare }); full.BareMetal = bare;
            int gone = full.Strike(new V3(0.33, -0.33, 0), Impact.Hole(outward, straight, 0.027, false, 0.04, false, 91), 0.02, 0.008, room); double lost = 4 - Area(full);
            double unpainted = 0; for (int i = 0; i < bare.Count; i += 3) unpainted += V3.Cross(full.P[bare[i + 1]] - full.P[bare[i]], full.P[bare[i + 2]] - full.P[bare[i]]).Length / 2;
            Check(lost < 0.006 && unpainted < 0.03 && (gone == 0 || !full.TooCoarse) && (gone > 0 || Near(lost, 0, 1e-9) && full.Moved.Count == 0 && full.Rim.Count == 0) && (room < 8000 || gone > 8) && (room > 10 || gone == 0), $"room for {room} vertices: removed {gone}, {lost * 10000:0} cm2 gone, {unpainted * 10000:0} cm2 bare");
        }
        // Long narrow plates, hit anywhere at any angle: with room to spare the mesh always gets fine enough.
        var dice = new Random(4); int refused = 0, most = 0; long sum = 0; const int Tries = 1500;
        for (int k = 0; k < Tries; k++)
        {
            double length = 0.2 + 5 * dice.NextDouble(), width = 0.004 + 0.8 * Math.Pow(dice.NextDouble(), 3), skew = (dice.NextDouble() - 0.5) * 4, turn = dice.NextDouble() * 6.3;
            V3 At(double x, double y) => new V3(x * Math.Cos(turn) - y * Math.Sin(turn), x * Math.Sin(turn) + y * Math.Cos(turn), 0);
            double u0 = 0.05 + 0.9 * dice.NextDouble(), v0 = 0.05 + 0.9 * dice.NextDouble(); V3 Corner(int a, int b) => At((a - u0) * length + (b - v0) * skew * width, (b - v0) * width);
            var strip = new MeshEdit(new List<V3> { Corner(0, 0), Corner(0, 1), Corner(1, 1), Corner(1, 0) }, Enumerable.Repeat(outward, 4).ToList(), new[] { new List<int> { 0, 1, 2, 0, 2, 3 } });
            double lean = dice.NextDouble() * 1.45, way = dice.NextDouble() * 6.3, wide = 0.008 + 0.02 * dice.NextDouble();
            var form = Impact.Hole(outward, new V3(Math.Sin(lean) * Math.Cos(way), Math.Sin(lean) * Math.Sin(way), Math.Cos(lean)), wide, false, 0.01, false, (uint)dice.Next());
            strip.Strike(default, form, 0.02, form.RadiusM < 0.015 ? Math.Max(0.005, form.RadiusM / 1.9) : form.RadiusM / 3.2, 100000);
            if (strip.TooCoarse) refused++; most = Math.Max(most, strip.Added.Count); sum += strip.Added.Count;
        }
        Check(refused == 0, $"with room to spare no hole is refused: {refused} of {Tries}, vertices on average {sum / Tries}, at most {most}");
        var coarse = Plate(true); double before2 = Area(coarse);
        var first = coarse.Tris[0]; var mid = (coarse.P[first[0]] + coarse.P[first[1]] + coarse.P[first[2]]) * (1.0 / 3);
        Check(coarse.Cut(mid, In, 0.02, 0.03, 0.01, 99, 0.02) == 0 && coarse.TooCoarse && Near(Area(coarse), before2, 1e-9), "a breach leaves plates alone that are much larger than itself");
        Check(coarse.Cut(mid, In, 0.02, 0.03, 0.01, 99) > 0, "without that limit the plate would have gone");
        var behind = new MeshEdit(new List<V3> { new V3(-1, -1, 0), new V3(-1, 1, 0), new V3(1, 1, 0), new V3(1, -1, 0), new V3(-1, -1, 0.3), new V3(-1, 1, 0.3), new V3(1.2, 0.1, 0.3) }, Enumerable.Repeat(outward, 7).ToList(), new[] { new List<int> { 0, 1, 2, 0, 2, 3, 4, 5, 6 } });
        behind.Refine(new V3(-0.2, 0.05, 0), 0.2, 0.025, 12, 8000); double inner = 0.5 * 2 * 2.2;
        Check(behind.Cut(new V3(-0.2, 0.05, 0), In, 0.1, 0.4, 0.02, 99, 0.12) > 10 && behind.Tris[0].Count > 0 && Enumerable.Range(0, behind.Tris[0].Count / 3).Where(i => behind.P[behind.Tris[0][i * 3]].Z > 0.25).Sum(i => V3.Cross(behind.P[behind.Tris[0][i * 3 + 1]] - behind.P[behind.Tris[0][i * 3]], behind.P[behind.Tris[0][i * 3 + 2]] - behind.P[behind.Tris[0][i * 3]]).Length / 2) > inner * 0.99, "a large plate further in does not stop the hole, and stays");
        var fine = Plate(true); fine.Refine(default, 0.45, 0.04, 6, 8000);
        Check(fine.Cut(default, In, 0.2, 0.03, 0.05, 99, 0.2) == cut && !fine.TooCoarse, "the limit changes nothing when there is room");
        var limit = Plate(); limit.Refine(default, 1, 0.001, 20, 500);
        Check(limit.Added.Count < 5000, "refinement is bounded, added " + limit.Added.Count);
    }
}

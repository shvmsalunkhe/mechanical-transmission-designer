namespace Mtd.Core.Calc;

/// <summary>Gear-tab inputs (defaults = the page's fresh values).</summary>
public sealed class GearInputs
{
    public string Family = "spur";                 // spur | helical | bevel | worm
    public double M = 1, Z1 = 20, Z2 = 40, Pa = 20, Face = 8, Beta = 20, Backlash = .15;
    public double ShaftDia1 = 5, ShaftDia2 = 5, BoreClearance = .20, ShaftAngle = 90, Starts = 1, Q = 10;
    public string BoreType = "hex";                // hex | round
    public double? BevelBack;                      // null = auto
}

/// <summary>Step-1/2 requirements and the step-4 shaft card (defaults = the page's fresh state).</summary>
public sealed class Requirements
{
    public double T = .5;                          // input torque N·m (gTorque when no journey requirement)
    public double Rpm = 1000;                      // input speed (gRPM)
    public string Mat = "PETG", Duty = "intermittent", Shaft = "steel", Screw = "M3";
    public string? Motor;                          // nema17 / nema23 / …; null → NEMA 17 frame
    public double Tserv = 40;
    public double? L10h;
    public double HoleComp = .2;
    public bool Housing = true;
    public Dictionary<string, string> BearingSel = new();   // b1 / b2 overrides (designation)

    // shaft card (step 4)
    public double ShLoad = 50, ShSpan = 50, ShPos = 25, ShYield = 250, ShSF = 2, ShDef = .2, ShE = 200;
}

public sealed class Project
{
    public string Name = "My gearbox project";
    public string Mechanism = "spur";
    public GearInputs Gear = new();
    public Requirements Req = new();
}

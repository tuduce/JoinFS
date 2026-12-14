using System;

namespace JoinFS
{
    public partial class Sim
    {
        /// <summary>
        /// Ground log: one line whenever an aircraft's placement state or the source of its CG height
        /// changes (Monitor, network), with the values it was placed by
        /// </summary>
        void LogGroundPlacement(Aircraft aircraft, GroundPlacement.Result placement, double localGround, double adjustment)
        {
            if (aircraft.groundLogState == placement.State && aircraft.groundLogCgSource == placement.CgSource)
            {
                return;
            }
            aircraft.groundLogState = placement.State;
            aircraft.groundLogCgSource = placement.CgSource;
            main.MonitorNetwork("GroundPlacement '" + aircraft.flightPlan.callsign + "' state=" + placement.State +
                " weight=" + placement.Weight.ToString("F2") +
                " gearHeight=" + placement.GearHeight.ToString("F2") + "m" +
                " localGround=" + (double.IsNaN(localGround) ? "n/a" : localGround.ToString("F2") + "m") +
                " cg=" + placement.CgHeight.ToString("F2") + "m (" + placement.CgSource + ")" +
                " adjustment=" + (adjustment * 100.0).ToString("F0") + "cm" +
                " altitude=" + placement.Altitude.ToString("F2") + "m" +
                " groundToSim=" + aircraft.groundToSim);
        }
    }
}

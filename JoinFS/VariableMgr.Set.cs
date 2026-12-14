using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace JoinFS
{
    public partial class VariableMgr
    {
        /// <summary>
        /// Set of variables
        /// </summary>
        public class Set
        {
            /// <summary>
            /// How long network updates of a variable are held off after the simulator itself
            /// changed it (not after our own writes, see <see cref="PendingWrites{T}"/>).
            /// MASTER: our own aircraft, so a shared-cockpit peer does not undo our switch before
            /// it has seen it. SLAVE: an injected aircraft, where the network is the authority and
            /// the hold only limits how fast we fight a model script that changes the value.
            /// </summary>
            public const double MASTER_DELAY = 5.0;
            public const double SLAVE_DELAY = 1.0;

            /// <summary>
            /// List of simconnect bundle requests - one per variable file, each covering every
            /// SimConnect-visible variable in that file in a single RequestDataOnSimObject call
            /// (rather than one request per variable, as before)
            /// </summary>
            public Dictionary<string, ScRequest> scRequests = [];
            readonly Dictionary<ScRequest, Bundle> scRequestBundles = [];

            /// <summary>
            /// List of integer variables
            /// </summary>
            public Dictionary<uint, int> integers = [];

            /// <summary>
            /// List of float variables
            /// </summary>
            public Dictionary<uint, float> floats = [];

            /// <summary>
            /// List of string8 variables
            /// </summary>
            public Dictionary<uint, string> string8s = [];

            /// <summary>
            /// List of change times
            /// </summary>
            public Dictionary<uint, double> startTimes = [];

            /// <summary>
            /// For each bitfield variable (e.g. LIGHT STATES), the bits this set's files declare
            /// with "mask:N". Only these bits are taken from the network; the others stay as the
            /// simulator has them, because another variable may own them (Plane.txt drives the
            /// strobe through LIGHT STROBE, not LIGHT STATES bit 4).
            /// </summary>
            readonly Dictionary<uint, int> declaredBits = [];

            /// <summary>
            /// Take the declared bits from the incoming bitfield and keep the rest from the current one
            /// </summary>
            public static int MergeDeclaredBits(int incoming, int current, int declared)
            {
                return (incoming & declared) | (current & ~declared);
            }

            /// <summary>
            /// Writes to the simulator waiting for their echo
            /// </summary>
            readonly PendingWrites<int> pendingIntegers;
            readonly PendingWrites<float> pendingFloats;
            readonly PendingWrites<string> pendingString8s;

            /// <summary>
            /// The simulator ignored a value we wrote: say once which variable stops being written
            /// </summary>
            void LogIgnored(uint vuid, object value)
            {
                string name = variableMgr.definitions.TryGetValue(vuid, out Definition definition) ? definition.scName : vuid.ToString();
                main.MonitorEvent("VARIABLE IGNORED - OBJECT:" + simId + " - " + name + " = " + value + " - not written again after " + PendingWrites<int>.MAX_ATTEMPTS + " writes without an echo");
            }

            /// <summary>
            /// Same integer value; a bitfield compares only its declared bits
            /// </summary>
            bool IntegersMatch(uint vuid, int a, int b)
            {
                return declaredBits.TryGetValue(vuid, out int declared) ? ((a ^ b) & declared) == 0 : a == b;
            }

            /// <summary>
            /// Same float value, within what survives the trip through the simulator
            /// (an event carries value * scalar as an integer)
            /// </summary>
            bool FloatsMatch(uint vuid, float a, float b)
            {
                double tolerance = 0.001;
                if (variableMgr.definitions.TryGetValue(vuid, out Definition definition) && definition.scEventName.Length > 0 && definition.scEventScalar != 0.0)
                {
                    tolerance = Math.Max(tolerance, 2.0 / Math.Abs(definition.scEventScalar));
                }
                return Math.Abs(a - b) <= tolerance;
            }

            /// <summary>
            /// Copy of the values for a snapshot (<see cref="Sim.Obj.CloneView"/>). Read it only:
            /// changes go to the live set, on the sim thread.
            /// </summary>
            public Set CloneView()
            {
                Set view = (Set)MemberwiseClone();
                view.integers = new(integers);
                view.floats = new(floats);
                view.string8s = new(string8s);
                view.startTimes = new(startTimes);
                view.scRequests = new(scRequests);
                return view;
            }

            /// <summary>
            /// Main instance
            /// </summary>
            readonly Main main;

            /// <summary>
            /// Variables manager
            /// </summary>
            readonly VariableMgr variableMgr;

            /// <summary>
            /// Simulator Id
            /// </summary>
            public uint simId;

            /// <summary>
            /// Is the object injected
            /// </summary>
            public bool injected;

            /// <summary>
            /// Convert integer to BCD
            /// </summary>
            static int ConvertToBCD(int value)
            {
                int result = 0;
                result += (value % 10);
                result += (value / 10 % 10) << 4;
                result += (value / 100 % 10) << 8;
                result += (value / 1000 % 10) << 12;
                return result;
            }

            /// <summary>
            /// Convert integer from BCD
            /// </summary>
            static int ConvertFromBCD(int value)
            {
                int result = 0;
                result += value & 0xf;
                result += ((value >> 4) & 0xf) * 10;
                result += ((value >> 8) & 0xf) * 100;
                result += ((value >> 12) & 0xf) * 1000;
                return result;
            }

            /// <summary>
            /// Convert integer to SimConnect
            /// </summary>
            static int ConvertToSimConnect(string units, int value)
            {
                // check units
                if (units == "bco16" || units == "frequency bcd16")
                {
                    return ConvertToBCD(value);
                }
                else if (units == "frequency bcd32" || units == "frequency adf bcd32")
                {
                    return ConvertToBCD(value) << 16;
                }
                // no conversion
                return value;
            }

            /// <summary>
            /// Convert integer from SimConnect
            /// </summary>
            static int ConvertFromSimConnect(string units, int value)
            {
                // check units
                if (units == "bco16")
                {
                    return ConvertFromBCD(value);
                }
                else if (units == "frequency bcd16")
                {
                    return ConvertFromBCD(value) + 10000;
                }
                else if (units == "frequency bcd32" || units == "frequency adf bcd32")
                {
                    return ConvertFromBCD(value >> 16);
                }
                // no conversion
                return value;
            }

            /// <summary>
            /// Constructor
            /// </summary>
            /// <param name="simId"></param>
            public Set(Main main, uint simId, bool injected, List<string> files)
            {
                this.main = main;
                this.variableMgr = main.variableMgr;
                this.simId = simId;
                this.injected = injected;
                pendingIntegers = new(IntegersMatch, (vuid, value) => LogIgnored(vuid, value));
                pendingFloats = new(FloatsMatch, (vuid, value) => LogIgnored(vuid, value));
                pendingString8s = new((vuid, a, b) => a == b, (vuid, value) => LogIgnored(vuid, value));
                // for each file
                foreach (var file in files)
                {
                    // add variables
                    AddFromFile(file);
                }
            }

            /// <summary>
            /// Get integer variable
            /// </summary>
            public int GetInteger(uint vuid)
            {
                // return value
                return integers.TryGetValue(vuid, out int value) ? value : 0;
            }

            /// <summary>
            /// Get integer variable, telling a value that was never received from a value of 0
            /// </summary>
            public bool TryGetInteger(uint vuid, out int value) => integers.TryGetValue(vuid, out value);

            /// <summary>
            /// Get float variable
            /// </summary>
            public float GetFloat(uint vuid)
            {
                // return value
                return floats.TryGetValue(vuid, out float value) ? value : 0.0f;
            }

            /// <summary>
            /// Get string8 variable
            /// </summary>
            public string GetString8(uint vuid)
            {
                // return value
                return string8s.TryGetValue(vuid, out string value) ? value : "";
            }

            /// <summary>
            /// Get COM frequency (MHz), preferring the 8.33kHz-capable float variable,
            /// falling back to the legacy BCD integer format for older network peers
            /// </summary>
            public float GetFrequency(uint vuid)
            {
                float value = GetFloat(vuid);
                return value != 0 ? value : GetInteger(vuid) / 100f;
            }

            /// <summary>
            /// Add variables from a file
            /// </summary>
            public void AddFromFile(string filename)
            {
                // check for file in definitions
                List<uint> vuids = variableMgr.GetFromFile(filename);

                // initialize start time for every declared variable, regardless of simulator state
                foreach (var vuid in vuids)
                {
                    if (variableMgr.definitions.TryGetValue(vuid, out Definition definition))
                    {
                        startTimes[vuid] = 0.0;
                        // remember which bits of the parent bitfield this file declares
                        if (definition.mask != 0)
                        {
                            declaredBits[definition.maskVuid] = (declaredBits.TryGetValue(definition.maskVuid, out int bits) ? bits : 0) | definition.mask;
                        }
                    }
                }

                // check if sim connected and object is valid
                if (main.sim != null && main.sim.Connected && simId != uint.MaxValue)
                {
#if XPLANE || CONSOLE
                    // check for xplane - unchanged, each dataref is still requested individually
                    if ((main.sim ?. xplane).IsConnected)
                    {
                        // for each variable
                        foreach (var vuid in vuids)
                        {
                            // request from xplane
                            main.sim.xplane.RequestVariable(simId, vuid);
                        }
                    }
#else
                    // simconnect: this whole file's variables were already bundled into a single
                    // read structure when the file was first loaded (see VariableMgr.RegisterBundle) -
                    // request it once instead of issuing one RequestDataOnSimObject per variable
                    Bundle bundle = variableMgr.GetBundle(filename);
                    // only request it if it actually finished registering with simconnect
                    // (fields stays null if RegisterVariableBundle hit an error)
                    if (bundle != null && bundle.fields != null)
                    {
                        // simconnect request
                        ScRequest scRequest = variableMgr.NextRequest;
                        // add request
                        scRequests[filename] = scRequest;
                        scRequestBundles[scRequest] = bundle;
                        // request the bundle from simconnect
                        main.sim?.RequestVariable(scRequest, bundle.scDefinition, simId);
                    }
#endif
                }
            }

            /// <summary>
            /// Stop requests
            /// </summary>
            public void StopRequests()
            {
                // check for valid object
                if (simId != uint.MaxValue)
                {
                    // for each request
                    foreach (var request in scRequests)
                    {
                        // stop request
                        main.sim?.StopRequest(request.Value, ScDefinition.ID0, simId);
                    }

                    // clear requests
                    scRequests.Clear();
                    scRequestBundles.Clear();
                }
            }

            /// <summary>
            /// Process variable data
            /// </summary>
            /// <param name="id"></param>
            /// <param name="data"></param>
            public void DetectSimconnect(ScRequest scRequest, object data)
            {
                // check for request - this is now a per-file bundle covering many variables,
                // not a single variable, so unpack every field in the received structure
                if (scRequestBundles.TryGetValue(scRequest, out Bundle bundle))
                {
                    // for each bundled variable
                    for (int index = 0; index < bundle.vuids.Count; index++)
                    {
                        uint vuid = bundle.vuids[index];

                        // check for variable
                        if (variableMgr.definitions.TryGetValue(vuid, out Definition definition))
                        {
                            // get the value of this field from the bundle structure
                            object fieldValue = bundle.fields[index].GetValue(data);

                            switch (definition.type)
                            {
                                case Definition.Type.INTEGER:
                                    {
                                        // get new value
                                        int value = (int)fieldValue;
                                        // check for mask
                                        if (definition.mask != 0)
                                        {
                                            // apply mask
                                            value = (value & definition.mask) != 0 ? 1 : 0;
                                        }
                                        // detect integer
                                        DetectInteger(vuid, ConvertFromSimConnect(definition.scUnits, value), false);
                                    }
                                    break;
                                case Definition.Type.FLOAT:
                                    {
                                        // detect float
                                        DetectFloat(vuid, (float)fieldValue, false);
                                    }
                                    break;
                                case Definition.Type.STRING8:
                                    {
                                        // detect string8
                                        DetectString8(vuid, (string)fieldValue);
                                    }
                                    break;
                            }
                        }
                    }
                }
            }

            /// <summary>
            /// Is this the user aircraft
            /// </summary>
            bool UserAircraft { get { return main.sim?.userAircraft != null && main.sim.userAircraft.simId == simId; } }

            /// <summary>
            /// Is the object a slave
            /// </summary>
            double DelayTime
            {
                get
                {
                    // check if user aircraft and entered another aircraft
                    if (UserAircraft && main.sim?.enteredAircraft != null)
                    {
                        // user is in another aircraft
                        return SLAVE_DELAY;
                    }
                    else
                    {
                        // injected aircraft are slaves
                        return injected ? SLAVE_DELAY : MASTER_DELAY;
                    }
                }
            }

            /// <summary>
            /// Process integer variable from X-Plane
            /// </summary>
            public void DetectInteger(uint vuid, int value, bool xplane)
            {
                // check for definition
                if (variableMgr.definitions.TryGetValue(vuid, out Definition definition))
                {
                    // check type
                    if (definition.type == Definition.Type.INTEGER)
                    {
                        // check if value has changed
                        if (integers.ContainsKey(vuid) == false || value != integers[vuid])
                        {
                            // hold off network updates only when the simulator itself changed the value:
                            // not for the echo of our own write, nor for bits of a bitfield we do not sync
                            if (pendingIntegers.IsEcho(vuid, value) == false && (integers.TryGetValue(vuid, out int previous) == false || IntegersMatch(vuid, value, previous) == false))
                            {
                                startTimes[vuid] = main.ElapsedTime + DelayTime;
                            }
                            // check for mask
                            if (definition.mask != 0)
                            {
#if XPLANE || CONSOLE
                                // check for mask variable
                                if (main.sim != null && main.sim.xplane.IsConnected && integers.ContainsKey(definition.maskVuid))
                                {
                                    // temporarily block updates
                                    startTimes[definition.maskVuid] = main.ElapsedTime + DelayTime;
                                    // update masked value
                                    if (value != 0)
                                    {
                                        integers[definition.maskVuid] |= definition.mask;
                                    }
                                    else
                                    {
                                        integers[definition.maskVuid] &= ~definition.mask;
                                    }
                                }

                                // monitor
                                main.MonitorVariables("DETECT VARIABLE - OBJECT:" + simId + " - " + definition.drName + " = " + value);
#else
                                // monitor
                                main.MonitorVariables("DETECT VARIABLE - OBJECT:" + simId + " - " + definition.scName + "(" + definition.mask + ") = " + value);
#endif
                            }
                            else
                            {
#if XPLANE || CONSOLE
                                // get dataref name
                                string name = definition.drName;
                                // add index
                                if (definition.drIndex > 0) name += ":" + definition.drIndex;
                                // monitor
                                main.MonitorVariables("DETECT VARIABLE - OBJECT:" + simId + " - " + name + " = " + value);
#else
                                main.MonitorVariables("DETECT VARIABLE - OBJECT:" + simId + " - " + definition.scName + " = " + value);
#endif
                            }
                            // update the local value
                            integers[vuid] = value;
                        }
                    }
                    else
                    {
                        main.MonitorEvent("ERROR - Unexpected variable type - " + definition.drName + " - " + definition.scName);
                    }
                }
            }

            /// <summary>
            /// Process float variable
            /// </summary>
            public void DetectFloat(uint vuid, float value, bool xplane)
            {
                // check for definition
                if (variableMgr.definitions.TryGetValue(vuid, out Definition definition))
                {
                    // check type
                    if (definition.type == Definition.Type.FLOAT)
                    {
                        // check if value has changed
                        if (floats.ContainsKey(vuid) == false || Math.Abs(value - floats[vuid]) > 0.001f)
                        {
                            // hold off network updates only when the simulator itself changed the value
                            if (pendingFloats.IsEcho(vuid, value) == false)
                            {
                                startTimes[vuid] = main.ElapsedTime + DelayTime;
                            }

#if XPLANE || CONSOLE
                            // get dataref name
                            string name = definition.drName;
                            // add index
                            if (definition.drIndex > 0) name += ":" + definition.drIndex;
                            // monitor
                            main.MonitorVariables("DETECT VARIABLE - OBJECT:" + simId + " - " + name + " = " + value);
#else
                            // monitor
                            main.MonitorVariables("DETECT VARIABLE - OBJECT:" + simId + " - " + definition.scName + " = " + value);
#endif
                            // update the local value
                            floats[vuid] = value;
                        }
                    }
                    else
                    {
                        main.MonitorEvent("ERROR - Unexpected variable type - " + definition.drName + " - " + definition.scName);
                    }
                }
            }

            /// <summary>
            /// Process string8 variable
            /// </summary>
            public void DetectString8(uint vuid, string value)
            {
                // check for definition
                if (variableMgr.definitions.TryGetValue(vuid, out Definition definition))
                {
                    // check type
                    if (definition.type == Definition.Type.STRING8)
                    {
                        // check if value has changed
                        if (string8s.ContainsKey(vuid) == false || value != string8s[vuid])
                        {
                            // hold off network updates only when the simulator itself changed the value
                            if (pendingString8s.IsEcho(vuid, value) == false)
                            {
                                startTimes[vuid] = main.ElapsedTime + DelayTime;
                            }
#if XPLANE || CONSOLE
                            // get dataref name
                            string name = definition.drName;
                            // add index
                            if (definition.drIndex > 0) name += ":" + definition.drIndex;
                            // monitor
                            main.MonitorVariables("DETECT VARIABLE - OBJECT:" + simId + " - " + name + " = " + value);
#else
                            main.MonitorVariables("DETECT VARIABLE - OBJECT:" + simId + " - " + definition.scName + " = " + value);
#endif
                            // update the local value
                            string8s[vuid] = value;
                        }
                    }
                    else
                    {
                        main.MonitorEvent("ERROR - Unexpected variable type - " + definition.drName + " - " + definition.scName);
                    }
                }
            }

            /// <summary>
            /// Update variables from a stream
            /// </summary>
            /// <param name="reader"></param>
            public void UpdateInteger(uint vuid, int value)
            {
                try
                {
                    // get actual vuid
                    vuid = variableMgr.LookupVuid(vuid);
                    // check for valid variable
                    if (variableMgr.definitions.TryGetValue(vuid, out Definition definition))
                    {

                        // reject any shared cockpit updates intended for pilot only
                        if (main.sim == null || main.sim.Connected == false || UserAircraft && (definition.pilot == false || main.sim.userAircraft.remoteFlightControl) || injected && definition.injected)
                        {
                            // bitfield: take only the declared bits, so it cannot fight a variable that owns another bit
                            if (declaredBits.TryGetValue(vuid, out int declared))
                            {
                                value = MergeDeclaredBits(value, integers.TryGetValue(vuid, out int current) ? current : 0, declared);
                            }

                            // check for newer value
                            if (startTimes.ContainsKey(vuid) == false || startTimes[vuid] < main.ElapsedTime)
                            {
                                // check if value is different, and not already written and on its way to the sim
                                if ((integers.ContainsKey(vuid) == false || value != integers[vuid]) && pendingIntegers.Due(vuid, value, main.ElapsedTime))
                                {
                                    // check if sim connected
                                    if (main.sim != null && main.sim.Connected && simId != uint.MaxValue)
                                    {
                                        // did we write the value to the sim
                                        bool written = false;
#if XPLANE || CONSOLE
                                        // check for valid dataref
                                        if (definition.drName.Length > 0)
                                        {
                                            // update x-plane
                                            main.sim ?. xplane.UpdateInteger(simId, vuid, value);
                                            written = true;
                                            // monitor
                                            main.MonitorVariables("UPDATE VARIABLE - OBJECT:" + simId + " - " + definition.drName + " = " + value);
                                        }
#else
                                        // check type and ignore mask values
                                        if (definition.type == Definition.Type.INTEGER && definition.mask == 0)
                                        {
                                            // check for smoke
                                            if (definition.smokeIndex >= 0)
                                            {
                                                // check for smoke on
                                                if (value != 0)
                                                {
                                                    // smoke on
                                                    main.sim?.DoSimEvent(simId, Sim.Event.SMOKE_ON, (uint)definition.smokeIndex);
                                                }
                                                else
                                                {
                                                    // smoke off
                                                    main.sim?.DoSimEvent(simId, Sim.Event.SMOKE_OFF, (uint)definition.smokeIndex);
                                                }
                                                written = true;
                                            }
                                            // check for event
                                            else if (definition.scEventName.Length > 0)
                                            {
                                                // event update
                                                main.sim?.DoSimEvent(simId, definition, (uint)ConvertToSimConnect(definition.scUnits, (int)(value * definition.scEventScalar)));
                                                written = true;
                                            }
                                            else if (definition.scName.Length > 0)
                                            {
                                                // update simconnect
                                                Sim.IntegerStruct data = new()
                                                {
                                                    value = ConvertToSimConnect(definition.scUnits, value)
                                                };
                                                main.sim?.UpdateVariable(definition.scDefinition, simId, data);
                                                written = true;
                                            }
                                            // monitor
                                            main.MonitorVariables("UPDATE VARIABLE - OBJECT:" + simId + " - " + definition.scName + " = " + value);
                                        }
                                        else
                                        {
                                            // update the value directly
                                            integers[vuid] = value;
                                            // monitor
                                            main.MonitorVariables("UPDATE VARIABLE - OBJECT:" + simId + " - " + definition.scName + "(" + definition.mask + ") = " + value);
                                        }
#endif
                                        if (written)
                                        {
                                            // wait for the echo instead of holding the variable
                                            pendingIntegers.Written(vuid, value, main.ElapsedTime);
                                        }
                                        else
                                        {
                                            // nothing went to the sim (a mask bit): hold as before
                                            startTimes[vuid] = main.ElapsedTime + DelayTime;
                                        }
                                    }
                                    // sim not connected
                                    else
                                    {
                                        // update the value directly
                                        integers[vuid] = value;
                                    }
                                }
                            }
                        }
                        else
                        {
                            // passive update
                            integers[vuid] = value;
                        }
                    }
                }
                catch (Exception ex)
                {
                    main.MonitorEvent("ERROR - Updating variable - " + ex.Message);
                }
            }

            /// <summary>
            /// Update variables from a stream
            /// </summary>
            /// <param name="reader"></param>
            public void UpdateIntegers(Dictionary<uint, int> variables)
            {
                // for each variable
                foreach (var variable in variables)
                {
                    // update integer
                    UpdateInteger(variable.Key, variable.Value);
                }
            }

            /// <summary>
            /// Update variables from a stream
            /// </summary>
            /// <param name="reader"></param>
            public void UpdateFloats(Dictionary<uint, float> variables)
            {
                try
                {
                    // get delay time
                    double delayTime = DelayTime;

                    // for each variable
                    foreach (var variable in variables)
                    {
                        // get vuid
                        uint vuid = variableMgr.LookupVuid(variable.Key);
                        // get value
                        float value = variable.Value;

                        // check for valid variable
                        if (variableMgr.definitions.TryGetValue(vuid, out Definition definition))
                        {

                            // reject any shared cockpit updates intended for pilot only, unless there's no live sim to push into anyway
                            if (main.sim == null || main.sim.Connected == false || UserAircraft && (definition.pilot == false || main.sim.userAircraft.remoteFlightControl) || injected && definition.injected)
                            {
                                // check for newer value
                                if (startTimes.ContainsKey(vuid) == false || startTimes[vuid] < main.ElapsedTime)
                                {
                                    // check if value is different, and not already written and on its way to the sim
                                    if ((floats.ContainsKey(vuid) == false || Math.Abs(value - floats[vuid]) > 0.001f) && pendingFloats.Due(vuid, value, main.ElapsedTime))
                                    {
                                        // check if sim connected
                                        if (main.sim != null && main.sim.Connected && simId != uint.MaxValue)
                                        {
                                            // did we write the value to the sim
                                            bool written = false;
#if XPLANE || CONSOLE
                                            // check for valid dataref
                                            if (definition.drName.Length > 0)
                                            {
                                                // update x-plane
                                                main.sim.xplane.UpdateFloat(simId, vuid, value);
                                                written = true;
                                                // monitor
                                                main.MonitorVariables("UPDATE VARIABLE - OBJECT:" + simId + " - " + definition.drName + " = " + value);
                                            }
#else
                                            // check type
                                            if (definition.type == Definition.Type.FLOAT)
                                            {
                                                // check for event
                                                if (definition.scEventName.Length > 0)
                                                {
                                                    // get scaled value
                                                    uint scaledValue = (uint)(value * definition.scEventScalar);
                                                    if (floats.ContainsKey(vuid) == false || Math.Abs((int)scaledValue - (int)(floats[vuid] * definition.scEventScalar)) > 2)
                                                    {
                                                        // event update
                                                        main.sim?.DoSimEvent(simId, definition, scaledValue);
                                                        written = true;
                                                        // monitor
                                                        main.MonitorVariables("UPDATE VARIABLE - OBJECT:" + simId + " - " + definition.scName + " = " + value);
                                                    }
                                                }
                                                else if (definition.scName.Length > 0)
                                                {
                                                    // update simconnect variable
                                                    Sim.FloatStruct data = new()
                                                    {
                                                        value = value
                                                    };
                                                    main.sim?.UpdateVariable(definition.scDefinition, simId, data);
                                                    written = true;
                                                    // monitor
                                                    main.MonitorVariables("UPDATE VARIABLE - OBJECT:" + simId + " - " + definition.scName + " = " + value);
                                                }
                                            }
                                            else
                                            {
                                                main.MonitorEvent("ERROR - Unexpected variable type - " + definition.drName + " - " + definition.scName);
                                            }
#endif
                                            if (written)
                                            {
                                                // wait for the echo instead of holding the variable
                                                pendingFloats.Written(vuid, value, main.ElapsedTime);
                                            }
                                            else
                                            {
                                                // nothing went to the sim: hold as before
                                                startTimes[vuid] = main.ElapsedTime + delayTime;
                                            }
                                        }
                                        // sim not connected
                                        else
                                        {
                                            // update the value directly
                                            floats[vuid] = value;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    main.MonitorEvent("ERROR - Updating variable - " + ex.Message);
                }
            }

            /// <summary>
            /// Update variables from a stream
            /// </summary>
            /// <param name="reader"></param>
            public void UpdateString8(Dictionary<uint, string> variables)
            {
                try
                {
                    // get delay time
                    double delayTime = DelayTime;

                    // for each variable
                    foreach (var variable in variables)
                    {
                        // get vuid
                        uint vuid = variableMgr.LookupVuid(variable.Key);
                        // get value
                        string value = variable.Value;
                        // check for valid variable
                        if (variableMgr.definitions.TryGetValue(vuid, out Definition definition))
                        {

                            // reject any shared cockpit updates intended for pilot only
                            if (main.sim == null || main.sim.Connected == false || UserAircraft && (definition.pilot == false || main.sim.userAircraft.remoteFlightControl) || injected && definition.injected)
                            {
                                // check for newer value
                                if (startTimes.ContainsKey(vuid) == false || startTimes[vuid] < main.ElapsedTime)
                                {
                                    // check if value is different, and not already written and on its way to the sim
                                    if ((string8s.ContainsKey(vuid) == false || value != string8s[vuid]) && pendingString8s.Due(vuid, value, main.ElapsedTime))
                                    {
                                        // check if sim connected
                                        if (main.sim != null && main.sim.Connected && simId != uint.MaxValue)
                                        {
                                            // did we write the value to the sim
                                            bool written = false;
#if XPLANE || CONSOLE
                                            // check for valid dataref
                                            if (definition.drName.Length > 0)
                                            {
                                                // update x-plane
                                                main.sim.xplane.UpdateString8(simId, vuid, value);
                                                written = true;
                                                // monitor
                                                main.MonitorVariables("UPDATE VARIABLE - OBJECT:" + simId + " - " + definition.drName + " = " + value);
                                            }
#else
                                            // check type
                                            if (definition.type == Definition.Type.STRING8 && definition.scName.Length > 0)
                                            {
                                                // update simconnect
                                                Sim.String8Struct data = new()
                                                {
                                                    value = value
                                                };
                                                main.sim.UpdateVariable(definition.scDefinition, simId, data);
                                                written = true;
                                                // monitor
                                                main.MonitorVariables("UPDATE VARIABLE - OBJECT:" + simId + " - " + definition.scName + " = " + value);
                                            }
                                            else
                                            {
                                                main.MonitorEvent("ERROR - Unexpected variable type - " + definition.drName + " - " + definition.scName);
                                            }
#endif
                                            if (written)
                                            {
                                                // wait for the echo instead of holding the variable
                                                pendingString8s.Written(vuid, value, main.ElapsedTime);
                                            }
                                            else
                                            {
                                                // nothing went to the sim: hold as before
                                                startTimes[vuid] = main.ElapsedTime + delayTime;
                                            }
                                        }
                                        // sim not connected
                                        else
                                        {
                                            // update the value directly
                                            string8s[vuid] = value;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    main.MonitorEvent("ERROR - Updating variable - " + ex.Message);
                }
            }
        }
    }
}

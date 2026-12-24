using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Configuration;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using JoinFS.Properties;
using System.Collections.Concurrent;
using JoinFS.Net;

namespace JoinFS
{
    public class Main
    {
        // default settings
        public const int DEFAULT_ACTIVITY_CIRCLE = 40;
        public const int DEFAULT_FOLLOW_DISTANCE = 80;

        /// <summary>Also the number of node key slots (<see cref="NodeKeyStore"/>).</summary>
        public const int MAX_INSTANCES = 4;

        /// <summary>
        /// Current version
        /// </summary>
        private static string version = "0.0.0";

        // Version getter
        public static string Version
        {
            get { return version; }
        }

        /// <summary>
        /// Current name
        /// </summary>
        private static string name = "";

        // Name getter
        public static string Name
        {
            get { return name; }
        }

        /// <summary>
        /// Parse a command-line true/false (also accepting 1/0) argument
        /// </summary>
        static bool ParseBoolArg(string value, bool fallback)
        {
            return value.Trim().ToLowerInvariant() switch
            {
                "true" or "1" => true,
                "false" or "0" => false,
                _ => fallback,
            };
        }

        /// <summary>
        /// Storage path
        /// </summary>
        public string storagePath = ".";

        /// <summary>
        /// Documents path
        /// </summary>
        public string documentsPath = ".";

        /// <summary>
        /// Unique identifier for this installation
        /// </summary>
        public Guid guid = Guid.Empty;
        public uint uuid = 0;

        // modules
        public Sim sim;

        /// <summary>
        /// The sim thread: runs Sim and the Recorder (docs/sim/sim-thread-architecture.md)
        /// </summary>
        public SimService simService;
        public Network network;
        public Substitution substitution;
        public Recorder recorder;
        public AddressBook addressBook;
        public Log log;
        public Monitor monitor;
        public Whazzup whazzup;
        /// <summary>The FSD server for the ATC client on this PC; null while the listener is off</summary>
        public AtcGateway atcGateway;
        FsdListener atcListener;

        /// <summary>
        /// This node's ATC presence: the logged-in station, else inactive. Replaced as a
        /// whole by <see cref="RefreshLocalAtc"/> on the app thread, so any thread reads it without a lock.
        /// </summary>
        public LocalAtc LocalAtc => localAtc;
        volatile LocalAtc localAtc = LocalAtc.Inactive;
        AtcStationInfo localAtcStation;

        public Notes notes;
        public Stats stats;
        public VariableMgr variableMgr;

        /// <summary>
        /// Settings
        /// </summary>
        public bool settingsPortEnabled = false;
        public ushort settingsPort = Network.DEFAULT_PORT;
        public string settingsNickname = "";
        public bool settingsConnectOnLaunch = false;
        public int settingsActivityCircle = DEFAULT_ACTIVITY_CIRCLE;
        public bool settingsHub = false;
        public string settingsHubDomain = "";
        public string settingsHubName = "";
        public string settingsHubAbout = "";
        public string settingsHubVoip = "";
        public string settingsHubEvent = "";
        public int settingsHubRelays = MeshManager.DefaultRelayBudget;
        public string settingsPassword = "";
        public bool settingsWhazzup = false;
        /// <summary>Let an ATC client on this PC connect (setting AtcFsd or -fsd), docs/ATC/atc-fsd-plan.md D3</summary>
        public bool settingsAtcFsd = false;
        /// <summary>The command line had <c>-atc</c> or <c>-airport</c>: logged once at startup</summary>
        bool oldAtcArgument = false;
        /// <summary>The command line had <c>-classicmatching</c> (the classic engine is gone): logged once at startup</summary>
        bool oldClassicMatchingArgument = false;
        public ushort settingsAtcFsdPort = DEFAULT_ATC_FSD_PORT;
        public bool settingsWhazzupPublic = false;
        public float settingsWhazzupDelay = 1.0f;
        public bool settingsMultiObjects = false;
        public bool settingsNoGui = false;

        /// <summary>
        /// Language of the Avalonia UI (-lang de), instead of the system's
        /// </summary>
        public string settingsLanguage = "";
        public bool settingsNoSim = false;
        /// <summary>Report a connected simulator to the network, so pilots send this node positions at the full rate (-feedfullrate)</summary>
        public bool settingsFeedFullRate = false;
        public bool settingsLoop = false;

        /// <summary>
        /// Journal each new recording to a working file (docs/recording/jfs2), so it can be recovered after a crash; -no-jfs2 switches it off
        /// </summary>
        public bool settingsJfs2Capture = true;
        public bool settingsXplane = false;
        public bool settingsTcas = false;
        public bool settingsScan = false;
        /// <summary>Write the position estimation log (Estimation/EstimationLog) - command-line only, not persisted</summary>
        public bool settingsEstimationLog = false;
        /// <summary>-estimator named an estimator this build does not have (reported once the monitor is up), or null</summary>
        public string settingsUnknownEstimator = null;
        /// <summary>-clock named a clock model this build does not have (reported once the monitor is up), or null</summary>
        public string settingsUnknownClock = null;
        /// <summary>-steering named a steering law this build does not have (reported once the monitor is up), or null</summary>
        public string settingsUnknownSteering = null;
        /// <summary>Stamp own-aircraft samples with the time their message was handled, not the simulator's clock (Estimation/SimClockStamper)</summary>
        public bool settingsDispatchTime = false;

        /// <summary>The UDP port this instance uses - it also tells the per-instance log files apart</summary>
        public ushort ActivePort => settingsPortEnabled ? settingsPort : Network.DEFAULT_PORT;

        // elevated platform (helipad/ship deck/rooftop) ground-trust feature - command-line only, not persisted
        public bool settingsElevatedPlatformRecognition = true;
        public int settingsElevatedPlatformThreshold = 50; // cm
        /// <summary>Seconds between retries of an injection the simulator rejected while still on the menu / loading - see Sim.FAILED_RETRY_MAX.</summary>
        public double settingsInjectionRetrySeconds = 10.0;
#if XPLANE || CONSOLE
        public bool settingsGenerateCsl = false;
        public bool settingsSkipCsl = false;
        /// <summary>Also generate one CSL model per livery of each aircraft (X-Plane)</summary>
        public bool settingsGenerateLiveries = false;
#endif

        public string settingsLocalAddress = "";

        /// <summary>Use IPv6 as well as IPv4 (the IPv6 setting; <c>-noipv6</c> turns it off for this run).</summary>
        public bool settingsIpv6 = true;

        /// <summary>Use IPv4 (<c>-noipv4</c> turns it off for this run, to test as an IPv6-only node; never stored).</summary>
        public bool settingsIpv4 = true;

        /// <summary>Join over legacy alone (<c>-legacyjoin</c> test switch, never stored), as before the stand-alone JFP2: by default a join asks over JFP2 first and over legacy after 2 s of silence.</summary>
        public bool settingsLegacyJoin = false;

        /// <summary>Hub setting (<c>Jfp2Only</c>, <c>-jfp2only</c> for this run): speak no legacy at all, so that only builds with the stand-alone JFP2 can join (scenario S12). Read when the network starts.</summary>
        public bool settingsJfp2Only = false;

#if CONSOLE
        public bool settingsBackground = false;
        public int settingsBackgroundDelay = 100;
        public string settingsComsWebhookUri = "";
        public string settingsComsWebhookMethod = "PUT";
        public bool settingsWebSocket = false;
        public int settingsWebSocketPort = 8765;
        public bool settingsWebSocketLog = false;
        WebhookService webhookService;
        WebSocketServer webSocketServer;
#endif

        /// <summary>
        /// shutdown JoinFS
        /// </summary>
        public string shutdown = null;

        /// <summary>
        /// Why the start failed, when it did: the window never opens, so Main shows it in a message box
        /// </summary>
        public string startupError = null;

        /// <summary>
        /// Multithreading lock object
        /// </summary>
        public object conch = new();

        /// <summary>
        /// instance ID
        /// </summary>
        public int instanceCount = 1;

        /// <summary>
        /// Thread for updates
        /// </summary>
        private readonly Thread _workThread;
        /// <summary>
        /// Finish work flag
        /// </summary>
        public volatile bool workFinish = false;
        /// <summary>
        /// Close main
        /// </summary>
        public void Close()
        {
            // check for thread
            if (_workThread != null)
            {
                // notify thread
                workFinish = true;
                _workThread.Join(5000);
            }

            // stop the sim thread - it closes the simulator link on its own thread
            if (simService != null)
            {
                simService.Stop();
            }
            else
            {
                sim?.Close();
            }

            // close systems
            atcListener?.Dispose();
            atcGateway?.Shutdown();
            if (network != null)
            {
                // leave session and stop the network thread
                network.Shutdown();
                // monitor
                MonitorEvent("Closed UDP port " + network.Snapshot.Port);
            }
#if CONSOLE
            webSocketServer?.Close();
#endif
            // save settings
            Settings.Default.Save();
        }

        // ElapsedTime at launch
        public double StartTime { get; private set; }

        // local time in seconds. Same clock as the network stack (SystemClock), so times stamped
        // on the network side (MessageMeta.ReceivedAt) compare directly with this.
        public double ElapsedTime
        {
            get
            {
                return SystemClock.Instance.Now;
            }
        }

        /// <summary>
        /// Construct main
        /// </summary>
        public Main()
        {
            try
            {
                // before anything reads Settings: a new install folder starts from the settings of the last one
                CarryOverSettings();
                UpgradeSettingsIfRequired();

                // get product name and file version
                Assembly assembly = Assembly.GetExecutingAssembly();
                // get name
                name = assembly.GetName().Name;
#if !CONSOLE
                // the installer waits for these to go before it replaces the files
                foreach (string failed in Install.RunningMarker.Hold(name))
                {
                    startupNotes.Add("Could not create the running marker " + failed);
                }
#endif
                // construct three part version number
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(assembly.Location);
                version = info.FileMajorPart.ToString() + '.' + info.FileMinorPart.ToString() + '.' + info.FileBuildPart.ToString();

                // get settings
                settingsPortEnabled = Settings.Default.LocalPortEnabled;
                settingsPort = Settings.Default.LocalPort;
                settingsNickname = Settings.Default.Nickname;
                settingsConnectOnLaunch = Settings.Default.ConnectOnLaunch;
                settingsActivityCircle = Settings.Default.ActivityCircle;
                settingsHub = Settings.Default.Hub;
                settingsHubDomain = Settings.Default.HubAddress;
                settingsHubName = Settings.Default.HubName;
                settingsHubAbout = Settings.Default.HubAbout;
                settingsHubVoip = Settings.Default.HubVoIP;
                settingsHubEvent = Settings.Default.HubEvent;
                settingsPassword = Settings.Default.Password;
                settingsWhazzup = Settings.Default.Whazzup;
                settingsWhazzupPublic = Settings.Default.WhazzupGlobal;
                settingsAtcFsd = Settings.Default.AtcFsd;
                settingsAtcFsdPort = Settings.Default.AtcFsdPort;
                settingsMultiObjects = Settings.Default.MultipleObjectsEveryone;
                settingsIpv6 = Settings.Default.Ipv6;
                settingsJfp2Only = Settings.Default.Jfp2Only;
                settingsLoop = Settings.Default.Loop;
                settingsXplane = Settings.Default.XPlane;
                settingsTcas = Settings.Default.TCAS;
                settingsScan = Settings.Default.ModelScanOnConnection;
#if XPLANE || CONSOLE
                settingsGenerateCsl = Settings.Default.GenerateCsl;
                settingsSkipCsl = Settings.Default.SkipCsl;
                settingsGenerateLiveries = Settings.Default.GenerateLiveries;
#endif

#if SERVER
                settingsNoSim = true;
#endif

#if XPLANE
                settingsXplane = true;
#endif

                // command line optins
                bool doCreate = false;
                string doJoin = null;
                bool doGlobal = false;
                string doPlay = "";
                bool doRecord = false;
                bool doQuit = false;
#if XPLANE || CONSOLE
                bool doPlugin = false;
#endif
                string simFolder = "";

                // get command line
                string[] args = Environment.GetCommandLineArgs();
                // process command line
                for (int index = 1; index < args.Length; index++)
                {
                    // check for option
                    if (args[index].Length > 0 && args[index][0] == '-')
                    {
                        // handle -- type options as well
                        string option = args[index].StartsWith("--") ? args[index][1..] : args[index];
                        // process option
                        switch (option)
                        {
                            case "-play":
                                // next parameter
                                index++;
                                // check for file name
                                if (index < args.Length)
                                {
                                    // play specified recording
                                    doPlay = args[index];
                                }
                                break;

                            case "-record":
                                // start new recording
                                doRecord = true;
                                break;

                            case "-loop":
                                // enable looping
                                settingsLoop = true;
                                break;

                            case "-no-jfs2":
                                // no working file, so no recovery after a crash
                                settingsJfs2Capture = false;
                                break;

                            case "-create":
                                // create network
                                doCreate = true;
                                break;

                            case "-rejoin":
                                // join network
                                doJoin = Settings.Default.JoinAddress;
                                break;

                            case "-join":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    // join network
                                    doJoin = args[index];
                                }
                                break;

                            case "-port":
                                // next parameter
                                index++;
                                // check for file name
                                if (index < args.Length)
                                {
                                    // get port
                                    if (ushort.TryParse(args[index], NumberStyles.Number, CultureInfo.InvariantCulture, out settingsPort))
                                    {
                                        // use port
                                        settingsPortEnabled = true;
                                    }
                                }
                                break;

                            case "-hub":
                                // enable hub mode
                                settingsHub = true;
                                break;

                            case "-noipv4":
                                // IPv6 only: this instance behaves as a node with no IPv4 route (test switch)
                                settingsIpv4 = false;
                                break;

                            case "-legacyjoin":
                                // join over legacy alone, to compare with the JFP2 join (test switch)
                                settingsLegacyJoin = true;
                                break;

                            case "-jfp2only":
                                // a JFP2-only hub, whatever the setting says (test switch)
                                settingsJfp2Only = true;
                                break;

                            case "-noipv6":
                                // IPv4 only, whatever the IPv6 setting says
                                settingsIpv6 = false;
                                break;

                            case "-localaddress":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    settingsLocalAddress = args[index];
                                }
                                break;

                            case "-hubdomain":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    // update hub domain
                                    settingsHubDomain = args[index];
                                }
                                break;

                            case "-hubname":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length && args[index].Length >= 3)
                                {
                                    // update hub name
                                    settingsHubName = args[index];
                                }
                                break;

                            case "-hubabout":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    // update hub about
                                    settingsHubAbout = args[index];
                                }
                                break;

                            case "-hubvoip":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    // update hub voice server
                                    settingsHubVoip = args[index];
                                }
                                break;

                            case "-hubevent":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    // update hub event
                                    settingsHubEvent = args[index];
                                }
                                break;

                            case "-hubrelays":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length && int.TryParse(args[index], out int relays) && relays >= 0)
                                {
                                    // update how many senders this node relays for at once
                                    settingsHubRelays = relays;
                                }
                                break;

                            case "-nickname":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    // update nickname
                                    settingsNickname = args[index];
                                }
                                break;

                            case "-activitycircle":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    if (int.TryParse(args[index], NumberStyles.Number, CultureInfo.InvariantCulture, out int val))
                                    {
                                        // update activity circle
                                        settingsActivityCircle = val;
                                    }
                                }
                                break;

                            case "-follow":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    if (Int32.TryParse(args[index], NumberStyles.Number, CultureInfo.InvariantCulture, out int val))
                                    {
                                        // update follow distance
                                        Settings.Default.FollowDistance = val;
                                    }
                                }
                                break;

                            case "-atc":
                                // the old manual ATC mode is gone (docs/ATC/atc-fsd-plan.md D11): accepted and ignored, with a log line
                                oldAtcArgument = true;
                                break;

                            case "-classicmatching":
                                // the classic matching engine is gone: accepted and ignored, with a log line
                                oldClassicMatchingArgument = true;
                                break;

                            case "-airport":
                                oldAtcArgument = true;
                                // its value is skipped too
                                index++;
                                break;

                            case "-autobroadcast":
                                // update auto broadcast
                                Settings.Default.AutoBroadcast = true;
                                break;

                            case "-lowbandwidth":
                                // update low bandwidth enabled
                                Settings.Default.LowBandwidth = true;
                                break;

                            case "-global":
                                doGlobal = true;
                                break;

                            case "-fsd":
                                // let an ATC client connect, on the port that may follow
                                settingsAtcFsd = true;
                                if (index + 1 < args.Length && ushort.TryParse(args[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out ushort fsdPort) && fsdPort > 0)
                                {
                                    settingsAtcFsdPort = fsdPort;
                                    index++;
                                }
                                break;

                            case "-whazzup":
                                settingsWhazzup = true;
                                break;

                            case "-whazzup-public":
                                settingsWhazzup = true;
                                settingsWhazzupPublic = true;
                                break;

                            case "-whazzupdelay":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    // update whazzup delay (finite, clamped); anything else keeps the default
                                    if (Whazzup.TryParseDelay(args[index], out float delay))
                                    {
                                        settingsWhazzupDelay = delay;
                                    }
                                }
                                break;

                            case "-nosim":
                                settingsNoSim = true;
                                settingsConnectOnLaunch = false;
                                break;

                            case "-feedfullrate":
                                settingsFeedFullRate = true;
                                break;

                            case "-nogui":
                                settingsNoGui = true;
                                break;

                            case "-lang":
                                index++;
                                if (index < args.Length)
                                {
                                    settingsLanguage = args[index];
                                }
                                break;

                            case "-quit":
                                doQuit = true;
                                settingsNoGui = true;
                                break;

                            case "-multiobjects":
                                settingsMultiObjects = true;
                                break;

                            case "-xplane":
                                settingsXplane = true;
                                break;

                            case "-tcas":
                                settingsTcas = true;
                                break;

                            case "-estimationlog":
                                settingsEstimationLog = true;
                                break;

                            case "-estimator":
                                // next parameter: the position estimator for remote objects (Estimation/EstimationRegistry)
                                index++;
                                if (index < args.Length && Estimation.EstimationRegistry.SelectEstimator(args[index]) == false)
                                {
                                    settingsUnknownEstimator = args[index];
                                }
                                break;

                            case "-clock":
                                // next parameter: the clock model for remote objects (Estimation/EstimationRegistry)
                                index++;
                                if (index < args.Length && Estimation.EstimationRegistry.SelectClock(args[index]) == false)
                                {
                                    settingsUnknownClock = args[index];
                                }
                                break;

                            case "-steering":
                                // next parameter: the steering law for remote objects, or "alternate" (Estimation/EstimationRegistry)
                                index++;
                                if (index < args.Length && Estimation.EstimationRegistry.SelectSteering(args[index]) == false)
                                {
                                    settingsUnknownSteering = args[index];
                                }
                                break;

                            case "-dispatchtime":
                                settingsDispatchTime = true;
                                break;

                            case "-simfolder":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    // get sim folder
                                    simFolder = args[index];
                                }
                                break;
#if XPLANE || CONSOLE
                            case "-installplugin":
                                // do plugin
                                doPlugin = true;
                                break;
#endif

                            case "-password":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    // get password
                                    settingsPassword = args[index];
                                }
                                break;

                            case "-scan":
                                settingsScan = true;
                                break;

                            case "-elevatedplatformrecognition":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    settingsElevatedPlatformRecognition = ParseBoolArg(args[index], settingsElevatedPlatformRecognition);
                                }
                                break;

                            case "-elevatedplatformthreshold":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length && Int32.TryParse(args[index], NumberStyles.Number, CultureInfo.InvariantCulture, out int elevatedPlatformThresholdVal))
                                {
                                    settingsElevatedPlatformThreshold = elevatedPlatformThresholdVal;
                                }
                                break;

                            case "-injectionretryseconds":
                                index++;
                                if (index < args.Length && Double.TryParse(args[index], NumberStyles.Float, CultureInfo.InvariantCulture, out double injectionRetrySecondsVal) && injectionRetrySecondsVal > 0.0)
                                {
                                    settingsInjectionRetrySeconds = injectionRetrySecondsVal;
                                }
                                break;

#if XPLANE || CONSOLE
                            case "-generatecsl":
                                settingsGenerateCsl = true;
                                break;

                            case "-skipcsldone":
                                settingsSkipCsl = true;
                                break;

                            case "-generateliveries":
                                settingsGenerateLiveries = true;
                                break;
#endif

#if CONSOLE
                            case "-background":
                                settingsBackground = true;
                                break;

                            case "-backgrounddelay":
                                // next parameter
                                index++;
                                // check for parameter
                                if (index < args.Length)
                                {
                                    if (int.TryParse(args[index], NumberStyles.Number, CultureInfo.InvariantCulture, out int delay))
                                    {
                                        // update background delay, never negative
                                        settingsBackgroundDelay = Math.Max(0, delay);
                                    }
                                }
                                break;

                            case "-comswebhookuri":
                                index++;
                                if (index < args.Length) settingsComsWebhookUri = args[index];
                                break;

                            case "-comswebhookmethod":
                                index++;
                                if (index < args.Length) settingsComsWebhookMethod = args[index].ToUpper();
                                break;

                            case "-websocket":
                                settingsWebSocket = true;
                                break;

                            case "-websocketport":
                                index++;
                                if (index < args.Length && int.TryParse(args[index], out int wsPort)) settingsWebSocketPort = wsPort;
                                break;

                            case "-websocketlog":
                                settingsWebSocketLog = true;
                                break;

                            case "-help":
                                Console.WriteLine(name + " (" + version + ")");
                                Console.WriteLine("");
                                Console.WriteLine("Usage: dotnet " + name + ".dll [options]");
                                Console.WriteLine("");
                                Console.WriteLine("  --create               " + Resources.Strings.Options_Create);
                                Console.WriteLine("  --join <address>       " + Resources.Strings.Options_Join);
                                Console.WriteLine("  --rejoin               " + Resources.Strings.Options_Rejoin);
                                Console.WriteLine("  --global               " + Resources.Strings.Options_Global);
                                Console.WriteLine("  --nickname <name>      " + Resources.Strings.Options_Nickname);
                                Console.WriteLine("  --port                 " + Resources.Strings.Options_Port);
                                Console.WriteLine("  --localaddress <ip>    Override local network address (use host LAN IP when running in Docker)");
                                Console.WriteLine("  --hub                  " + Resources.Strings.Tip_HubMode);
                                Console.WriteLine("  --hubdomain <domain>   " + Resources.Strings.Tip_HubDomain);
                                Console.WriteLine("  --hubname <name>       " + Resources.Strings.Tip_HubName);
                                Console.WriteLine("  --hubabout <details>   " + Resources.Strings.Tip_HubAbout);
                                Console.WriteLine("  --hubvoip <details>    " + Resources.Strings.Tip_HubVoice);
                                Console.WriteLine("  --hubevent <details>   " + Resources.Strings.Tip_HubEvent);
                                Console.WriteLine("  --hubrelays <number>   " + Resources.Strings.Tip_HubRelays);
                                Console.WriteLine("  --password <password>  " + Resources.Strings.Tip_Password);
                                Console.WriteLine("  --play <.jfs file>     " + Resources.Strings.Options_Play);
                                Console.WriteLine("  --record               " + Resources.Strings.Options_Record);
                                Console.WriteLine("  --loop                 " + Resources.Strings.Tip_Loop);
                                Console.WriteLine("  --activitycircle <nm>  " + Resources.Strings.Options_ActivityCircle);
                                Console.WriteLine("  --follow <nm>          " + Resources.Strings.Options_Follow);
                                Console.WriteLine("  --lowbandwidth         " + Resources.Strings.Tip_LowBandwidth);
                                Console.WriteLine("  --fsd [port]           " + Resources.Strings.Tip_AtcFsd);
                                Console.WriteLine("  --whazzup              " + Resources.Strings.Tip_Whazzup);
                                Console.WriteLine("  --whazzup-public       " + Resources.Strings.Tip_WhazzupGlobal);
                                Console.WriteLine("  --whazzupdelay <sec>   " + Resources.Strings.Options_WhazzupDelay);
                                Console.WriteLine("  --background           " + Resources.Strings.Options_Background);
                                Console.WriteLine("  --backgrounddelay <ms> Idle delay of the --background shutdown poll (default 100, 0 to spin)");
                                Console.WriteLine("  --nosim                " + Resources.Strings.Options_NoSim);
                                Console.WriteLine("  --nogui                " + Resources.Strings.Options_NoGui);
                                Console.WriteLine("  --multiobjects         " + Resources.Strings.Tip_MultiObjects);
                                Console.WriteLine("  --simfolder \"<folder>\" " + Resources.Strings.Options_SimFolder);
                                Console.WriteLine("  --scan                 " + Resources.Strings.ScanForModels);
                                Console.WriteLine("  --generatecsl          " + Resources.Strings.Option_GenerateCsl);
                                Console.WriteLine("  --skipcsldone          " + Resources.Strings.Option_SkipCsl);
                                Console.WriteLine("  --xplane               " + Resources.Strings.Tip_Xplane);
                                Console.WriteLine("  --installplugin        " + Resources.Strings.Options_InstallPlugin);
                                Console.WriteLine("  --tcas                 " + Resources.Strings.Tip_TCAS);
                                Console.WriteLine("  --quit                 " + Resources.Strings.Options_Quit);
                                Console.WriteLine("  --help                 " + Resources.Strings.Options_Help);
                                Console.WriteLine("  --comswebhookuri <uri> Webhook URI (comsupdate): COM1/COM2 changes of pilots, and the ATIS stations coming and going");
                                Console.WriteLine("  --comswebhookmethod    HTTP method of the webhook (POST|PUT|PATCH|GET, default PUT; GET sends no body and no ATIS stations)");
                                Console.WriteLine("  --websocket            Enable WebSocket server broadcasting aircraft data");
                                Console.WriteLine("  --websocketport <port> WebSocket server port (default 8765)");
                                Console.WriteLine("  --feedfullrate         Ask pilots for positions at the full 20 Hz rate (a node without simulator gets 1 in 32), for a smooth WebSocket feed");
                                Console.WriteLine("  --websocketlog         Log WebSocket events and webhook calls (default false)");
                                Console.WriteLine("  --elevatedplatformrecognition <true|false>       Confirm on-ground mismatches (any aircraft type) against local radar altitude instead of always trusting local terrain mesh (default true)");
                                Console.WriteLine("  --elevatedplatformthreshold <cm>                 Minimum elevation mismatch before elevated platform recognition engages (default 50)");
                                Console.WriteLine("  --injectionretryseconds <s>                      Delay before retrying an injection the simulator rejected while loading (default 10)");
                                Console.WriteLine("");
                                Console.WriteLine("Interactive key commands:");
                                Console.WriteLine("");
                                Console.WriteLine("S                        Show session details");
                                Console.WriteLine("A                        Show aircraft details");
                                Console.WriteLine("Escape                   Close JoinFS");
                                Console.WriteLine("Ctrl + N                 Toggle the network connection");
                                Console.WriteLine("Ctrl + S                 Toggle the simulator connection");
                                Console.WriteLine("Ctrl + Q                 Scan for models");
                                Console.WriteLine("");
                                Console.WriteLine("");
                                Console.WriteLine("Install the X-Plane plugin:");
                                Console.WriteLine("");
                                Console.WriteLine("dotnet " + name + ".dll --installplugin --simfolder \"<folder>\"");
                                throw new Exception();
#endif
                        }
                    }
                }

                // record launch time
                StartTime = ElapsedTime;

                // get all JoinFS instances
                Process[] instances = System.Diagnostics.Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(System.Reflection.Assembly.GetEntryAssembly().Location));
                // get this instance
                Process thisInstance = System.Diagnostics.Process.GetCurrentProcess();

                // check for quit
                if (doQuit)
                {
                    // for each instance
                    foreach (var instance in instances)
                    {
                        // check for this instance
                        if (instance.Id != thisInstance.Id)
                        {
                            // kill instance
                            instance.Kill();
                        }
                    }
                    // shutdown
                    shutdown = "";
                }

                // check for maximum instance count
                if (instances.Length > MAX_INSTANCES)
                {
                    // close
                    shutdown = Resources.Strings.MaxInstances;
                }

                try
                {
                    // get storage path
                    storagePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
                    // check if it does not exist
                    if (Directory.Exists(storagePath) == false)
                    {
                        // create storage path
                        Directory.CreateDirectory(storagePath);
                    }

                    // get documents path
                    documentsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), name);
                    // check if it does not exist
                    if (Directory.Exists(documentsPath) == false)
                    {
                        // create storage path
                        Directory.CreateDirectory(documentsPath);
                    }
                }
                catch (Exception ex)
                {
                    ShowMessage(FileErrorMessage(ex));
                }

                // read guid
                try
                {
                    // check for invalid guid
                    if (Settings.Default.LastPosition == Guid.Empty)
                    {
                        // generate new one
                        Settings.Default.LastPosition = Guid.NewGuid();
                    }

                    // get guid
                    guid = Settings.Default.LastPosition;
                }
                catch
                {
                    // create new guid
                    guid = Guid.NewGuid();
                    // save guid
                    Settings.Default.LastPosition = guid;
                }

#if !NO_HUBS
                // four byte identifier
                uuid = UserDirectory.MakeUuid(guid);
#endif

                // create monitor module
                monitor = new Monitor(this);

#if FS2020
                MonitorEvent("Starting JoinFS-FS2020 v" + version);
#elif FS2024
                MonitorEvent("Starting JoinFS-FS2024 v" + version);
#elif XPLANE
                MonitorEvent("Starting JoinFS-XPLANE v" + version);
#elif P3D
                MonitorEvent("Starting JoinFS-P3D v" + version);
#elif FSX
                MonitorEvent("Starting JoinFS-FSX v" + version);
#elif SERVER
                MonitorEvent("Starting JoinFS-SERVER v" + version);
#elif CONSOLE
                MonitorEvent("Starting JoinFS-CONSOLE v" + version);
#else
                MonitorEvent("Starting JoinFS v" + version);
#endif
                foreach (string line in startupNotes) MonitorEvent(line);

                // create modules
                log = new Log(this);
                sim = new Sim(this);
                network = new Network(this);
#if !SERVER
                substitution = new Substitution(this);

                // try to resolve the simulator folder from the simulator's own recorded
                // install location before ever asking the user - see SimPathDetector
#if FS2020
                substitution.EnsureFoldersConfigured("Microsoft Flight Simulator 2020", out _);
                // no eager scan here - the FS2020 addons list isn't loaded until the sim connects
#elif FS2024
                substitution.EnsureFoldersConfigured("Microsoft Flight Simulator 2024", out _);
                // no eager scan here - FS2024 community models come from a live SimConnect request
#elif FSX
                if (substitution.EnsureFoldersConfigured("Microsoft Flight Simulator X", out string fsxSimName))
                {
                    substitution.Scan(false, fsxSimName);
                }
#elif P3D
                if (substitution.EnsureFoldersConfigured("Prepar3D v5", out string p3dSimName))
                {
                    substitution.Scan(false, p3dSimName);
                }
#elif XPLANE
                if (substitution.EnsureFoldersConfigured("X-Plane", out string xplaneSimName))
                {
                    substitution.Scan(false, xplaneSimName);
                }
#endif
#endif
                recorder = new Recorder(this);
                addressBook = new AddressBook(this);
                whazzup = new Whazzup(this);
                if (settingsAtcFsd)
                {
                    StartAtcFsd();
                }
                RefreshLocalAtc();
                if (oldAtcArgument)
                {
                    MonitorEvent("The command-line options -atc and -airport no longer do anything: to control, log in with an ATC client (for example EuroScope) and start JoinFS with -fsd or turn on the ATC client connection in Settings");
                }
                if (oldClassicMatchingArgument)
                {
                    MonitorEvent("The command-line option --classicmatching no longer does anything: the smart matching engine is the only one");
                }
                notes = new Notes(this);
                stats = new Stats();
                variableMgr = new VariableMgr(this);

#if !CONSOLE
                // fetch the pilot's SimBrief flight plan on startup if a username is already saved and auto-import
                // is enabled - this is a cloud API call independent of the simulator, so it doesn't need to wait
                // for a connection
                if (Settings.Default.SimBriefAutoImport && string.IsNullOrWhiteSpace(Settings.Default.SimBriefUsername) == false)
                {
                    _ = sim.RefreshUserFlightPlanFromSimBriefAsync();
                }
#endif

                // check for specified sim folder
                if (simFolder.Length > 0)
                {
                    // initialize sim folder
                    substitution.LoadFolders();
#if XPLANE
                    simFolder = XPlaneInstallLocator.NormalizeFolder(simFolder);
#endif
                    substitution.simFolder = simFolder;
                    substitution.SaveFolders();
                    Settings.Default.XPlaneFolder = simFolder;
                }

#if NO_CREATE
                // disable hub mode
                doCreate = false;
                settingsHub = false;
#endif

#if CONSOLE
                // disable nogui option
                settingsNoGui = true;
#endif

                // load airports
                LoadAirportDetails();
                // load log
                log.Load();
#if XPLANE || CONSOLE
                // check for xplane
                if (settingsXplane)
                {
                    // load substitution
                    ScheduleSubstitutionLoad();
                }
                // check for install plugin
                if (doPlugin)
                {
                    sim.xplane.InstallPluginIntoKnownFolder();
                    shutdown = "Finished plugin install.";
                }
#endif

                // port
                ushort port = ActivePort;
                // open port
                if (network.Open(port))
                {
                    // monitor
                    MonitorEvent("Opened UDP port " + port);
                    if (settingsHub)
                    {
                        // monitor
                        MonitorEvent("Started hub '" + settingsHubName + "'");
                    }
                }

                // check for Hub mode enabled
                if (doCreate || settingsHub)
                {
                    // leave network
                    network.ScheduleLeave();
                    // create network
                    network.ScheduleCreate();
                }

                // check for join global option
                if (doGlobal || Settings.Default.Global)
                {
                    // auto join
                    network.ScheduleJoinGlobal();
                }

                // check for join option
                if (doJoin != null)
                {
                    // join network
#if NO_HUBS
                    Join(AddressCodec.DecodeIP(doJoin.TrimStart(' ').TrimEnd(' ')));
#else
                    Join(doJoin.TrimStart(' ').TrimEnd(' '));
#endif
                }

                // check for play option
                if (doPlay != "")
                {
                    // try to open file
                    try
                    {
                        StreamReader stream = new(doPlay);
                        if (stream != null)
                        {
                            // try to open file
                            BinaryReader reader = new(stream.BaseStream);
                            if (reader != null)
                            {
                                // read recording
                                recorder.Load(recorder.Parse(reader), false);
                                // start playing
                                recorder.StartPlay();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        ShowMessage(ex.Message);
                    }
                }

                // check for record option
                if (doRecord)
                {
                    // start recording
                    recorder.StartRecord(false);
                }

                // monitor
                MonitorEvent("Start complete");

                // start work thread
                // start the sim thread (Sim and Recorder), then the work thread
                simService = new SimService(new MainSimWork(this), () => ElapsedTime, MonitorEvent);
                simService.Start();
                _workThread = new Thread(new ThreadStart(DoWork));
                _workThread.Start();
#if CONSOLE
                webhookService = settingsComsWebhookUri.Length > 0 ? new WebhookService(this) : null;
                webSocketServer = settingsWebSocket ? new WebSocketServer(this) : null;
#endif
            }
            catch (Exception ex)
            {
                MonitorEvent("Startup failed: " + ex);
                startupError = FileErrorMessage(ex);
                shutdown = "ERROR - " + startupError;
            }
        }

        /// <summary>What happened before the log existed, written to it as soon as it does.</summary>
        readonly List<string> startupNotes = [];

        /// <summary>See <see cref="Install.SettingsCarryOver"/>.</summary>
        void CarryOverSettings()
        {
            try
            {
                string config = System.Configuration.ConfigurationManager.OpenExeConfiguration(System.Configuration.ConfigurationUserLevel.PerUserRoamingAndLocal).FilePath;
                // the .NET Framework builds (3.2.x) kept theirs under a "JoinFS" company folder
                string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JoinFS");
                if (Install.SettingsCarryOver.Run(config, [old]) is { } from)
                {
                    startupNotes.Add("Settings carried over from " + from);
                }
            }
            catch (Exception ex)
            {
                // the defaults then, as before
                startupNotes.Add("Could not carry the settings over: " + ex.Message);
            }
        }

        static void UpgradeSettingsIfRequired()
        {
            if (Settings.Default.MigratedSettings == false)
            {
                // Prevent multiple instances from upgrading settings at the same time.
                System.Threading.Mutex mutex = new(false, "JoinFS_SettingsUpgrade_Mutex");
                bool acquired = false;
                try
                { 
                    try
                    {
                        acquired = mutex.WaitOne(5000);
                    }
                    catch (AbandonedMutexException)
                    {
                        // another process terminated while holding the mutex, we can continue
                        acquired = true;
                    }

                    try
                    {
                        // Try to upgrade settings. Only mark as migrated if Upgrade() succeeds.
                        Settings.Default.Upgrade();
                        Settings.Default.MigratedSettings = true;
                        Settings.Default.Save();
                    }
                    catch (System.Configuration.ConfigurationErrorsException ex)
                    {
                        // Log and continue with defaults; do not let this abort startup.
                        System.Diagnostics.Trace.WriteLine("Settings upgrade failed: " + ex);
                    }
                    catch (Exception ex)
                    {
                        // Catch-all to avoid crashing the application during startup.
                        System.Diagnostics.Trace.WriteLine("Settings upgrade unexpected error: " + ex);
                    }
                }
                finally
                {
                    try
                    {
                        if (acquired && mutex != null)
                        {
                            mutex.ReleaseMutex();
                        }
                    }
                    catch { }
                    try { mutex?.Dispose(); } catch { }
                }
            }
        }

        public static void LaunchEncoded(string command)
        {
            var p = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo(Program.Code(command, false, 1234))
                {
                    UseShellExecute = true
                }
            };
            p.Start();
        }

        public static void Launch(string command)
        {
            var p = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo(command)
                {
                    UseShellExecute = true
                }
            };
            p.Start();
        }

        /// <summary>
        /// Scheduled operations
        /// </summary>
        volatile bool scheduleSubstitutionLoad = false;
        volatile bool scheduleSubstitutionMatch = false;
        volatile bool scheduleSubstitutionSave = false;
        volatile bool scheduleSubstitutionClear = false;
        volatile bool scheduleHeightAdjustmentLoad = false;
        volatile bool scheduleHeightAdjustmentSave = false;
        volatile bool substitutionLoadRunning = false;

        /// <summary>
        /// Schedule substitution load
        /// </summary>
        public void ScheduleSubstitutionLoad()
        {
            substitutionLoaded = false;
            scheduleSubstitutionLoad = true;
        }

        /// <summary>
        /// The substitution load of the current simulator connection has run to its end
        /// </summary>
        volatile bool substitutionLoaded = false;

        /// <summary>
        /// The simulator went away: its models must be loaded again before anything waits on them
        /// </summary>
        public void ForgetSubstitutionLoaded()
        {
            substitutionLoaded = false;
        }

        /// <summary>
        /// The models of the simulator are loaded, scanned (when the scan on connection is set) and matched (any thread).
        /// Whatever needs the models, like the automatic join of the network, waits for this.
        /// </summary>
        public bool ModelsReady => substitutionLoaded && !scheduleSubstitutionLoad && !substitutionLoadRunning
            && !scheduleSubstitutionMatch && !(substitution?.ScanRunning ?? false);

        /// <summary>
        /// Schedule substitution load
        /// </summary>
        //public void ScheduleSubstitutionMatch()
        //{
        //    scheduleSubstitutionMatch = true;
        //}

        /// <summary>
        /// Schedule substitution save
        /// </summary>
        public void ScheduleSubstitutionSave()
        {
            scheduleSubstitutionSave = true;
        }

        /// <summary>
        /// Schedule substitution clear
        /// </summary>
        public void ScheduleSubstitutionClear()
        {
            scheduleSubstitutionClear = true;
        }

        /// <summary>
        /// Schedule height adjustment load
        /// </summary>
        public void ScheduleHeightAdjustmentLoad()
        {
            scheduleHeightAdjustmentLoad = true;
        }

        /// <summary>
        /// Schedule height adjustment save
        /// </summary>
        public void ScheduleHeightAdjustmentSave()
        {
            scheduleHeightAdjustmentSave = true;
        }

        /// <summary>The port an ATC client connects to, unless set</summary>
        public const ushort DEFAULT_ATC_FSD_PORT = 6809;

        /// <summary>
        /// Start the listener for the ATC client on this PC and the gateway behind it. Nothing exists before this runs (D3).
        /// </summary>
        void StartAtcFsd()
        {
            atcFsdFailed = false;
            uint vuidSquawk = VariableMgr.CreateVuid("transponder code:1");
            // stage 9 (Variables.cs): MSFS sends its state as "transponder state:1", X-Plane under its dataref name, because the two
            // number the states differently; the ident is one variable. A node that sends none of them is "unknown", shown as mode C.
            uint vuidState = VariableMgr.CreateVuid("transponder state:1");
            uint vuidXPlaneState = VariableMgr.CreateVuid("sim/cockpit/radios/transponder_mode");
            uint vuidIdent = VariableMgr.CreateVuid("transponder ident:1");
            var traffic = new SimViewTraffic(
                () => sim?.View,
                () => network?.LocalId ?? default,
                nuid => network?.Peers.GetNodeName(nuid) ?? "",
                aircraft => aircraft.variableSet?.GetInteger(vuidSquawk) ?? 0,
                aircraft =>
                {
                    VariableMgr.Set variables = aircraft.variableSet;
                    if (variables == null) return (AtcTransponder.Unknown, false);
                    AtcTransponder mode =
                        variables.TryGetInteger(vuidState, out int msfs) ? SimViewTraffic.FromMsfs(msfs) :
                        variables.TryGetInteger(vuidXPlaneState, out int xplane) ? SimViewTraffic.FromXPlane(xplane) :
                        AtcTransponder.Unknown;
                    return (mode, variables.GetInteger(vuidIdent) != 0);
                });
            var gateway = new AtcGateway(MonitorEvent, traffic, network?.Atc);
            var listener = new FsdListener(gateway, EnqueueCommand, MonitorEvent);
            if (listener.Start(settingsAtcFsdPort))
            {
                atcGateway = gateway;
                atcListener = listener;
            }
            else
            {
                listener.Dispose();
                gateway.Shutdown();
                atcFsdFailed = true;
            }
        }

        /// <summary>The listener was asked for and could not be opened (the port is in use). Read under <see cref="conch"/>.</summary>
        bool atcFsdFailed;

        /// <summary>The port the ATC client listener is open on, or 0 while it is off. Read under <see cref="conch"/>.</summary>
        public int AtcFsdPort => atcListener?.Port ?? 0;

        /// <summary>See <see cref="atcFsdFailed"/>.</summary>
        public bool AtcFsdFailed => atcFsdFailed;

        /// <summary>
        /// Turn the ATC client connection on or off, or move it to another port, while JoinFS runs (the settings card, plan stage 5).
        /// Off closes the port and disconnects the client; the station goes with it. App thread only: the UI posts it with
        /// <see cref="EnqueueCommand"/>.
        /// </summary>
        public void SetAtcFsd(bool enabled, ushort port)
        {
            settingsAtcFsd = enabled;
            settingsAtcFsdPort = port;

            atcListener?.Dispose();
            atcListener = null;
            atcGateway?.Shutdown();
            atcGateway = null;
            atcFsdFailed = false;

            if (enabled)
            {
                StartAtcFsd();
            }
            // the station is gone (or never was): LocalAtc goes back to inactive, and peers are told
            RefreshLocalAtc();
        }

        /// <summary>
        /// Work out <see cref="LocalAtc"/> again, from the station (docs/ATC/atc-fsd-plan.md, stage 3).
        /// The work loop calls it when the station changes. App thread (or startup).
        /// A change a peer can see goes out as a <c>PeerInfo</c> at once.
        /// </summary>
        public void RefreshLocalAtc()
        {
            AtcStationInfo station = atcGateway?.Station;
            LocalAtc next = LocalAtc.Resolve(station);
            LocalAtc before = localAtc;
            localAtcStation = station;
            if (next == before) return;
            localAtc = next;
            if (!next.SamePresenceAs(before))
            {
                network?.Peers.SendPeerInfoToAll();
            }
        }

        /// <summary>
        /// Where this node's controller is, in degrees: the station's own position, else its airport's. False when neither is known.
        /// </summary>
        public bool TryGetLocalAtcPosition(out double latitude, out double longitude)
        {
            LocalAtc atc = localAtc;
            if (atc.HasPosition)
            {
                latitude = Math.Min(90.0, Math.Max(-90.0, atc.Latitude));
                longitude = Math.Min(180.0, Math.Max(-180.0, atc.Longitude));
                return true;
            }
            if (airportList.TryGetValue(atc.Airport, out Airport airport))
            {
                latitude = Math.Min(90.0, Math.Max(-90.0, airport.latitude));
                longitude = Math.Min(180.0, Math.Max(-180.0, airport.longitude));
                return true;
            }
            latitude = 0.0;
            longitude = 0.0;
            return false;
        }

        private readonly ConcurrentQueue<Action> _commandQueue = new();

        // Call this helper method instead of setting 'schedule* = true'
        public void EnqueueCommand(Action command)
        {
            _commandQueue.Enqueue(command);
        }

        /// <summary>
        /// A UI command for the simulator: run <paramref name="command"/> on the sim thread, then
        /// publish a new snapshot. Does nothing without a sim.
        /// </summary>
        public void SimCommand(Action<Sim> command)
        {
            Sim target = sim;
            if (target == null) return;
            PostToSim(() =>
            {
                command(target);
                target.MarkViewDirty();
            });
        }

        /// <summary>
        /// Ask the sim thread for something and wait for the answer (UI code)
        /// </summary>
        public T InvokeOnSim<T>(Func<Sim, T> query)
        {
            Sim target = sim;
            if (target == null) return default;
            SimService service = simService;
            return service != null ? service.Invoke(() => query(target)) : query(target);
        }

        /// <summary>
        /// Run an action on the sim thread (the work loop if the sim thread isn't running yet)
        /// </summary>
        public void PostToSim(Action action)
        {
            SimService service = simService;
            if (service != null)
            {
                service.Post(action);
            }
            else
            {
                EnqueueCommand(action);
            }
        }

        /// <summary>
        /// Work thread
        /// </summary>
        void DoWork()
        {
            // create stopwatch
            Stopwatch sw = Stopwatch.StartNew();

            while (workFinish == false)
            {
                // get start time
                long start = sw.ElapsedMilliseconds;

                lock (conch)
                {
                    // Sim and the Recorder run on the sim thread (SimService)
                    network.DoWork();
                    whazzup.DoWork();
                    atcGateway?.Tick((long)(ElapsedTime * 1000.0));
                    if (!ReferenceEquals(atcGateway?.Station, localAtcStation)) RefreshLocalAtc();
                    notes.DoWork();
#if CONSOLE
                    webhookService?.DoWork();
                    webSocketServer?.DoWork();
#endif

                    // Process all pending commands
                    while (_commandQueue.TryDequeue(out Action command))
                    {
                        try { command(); }
                        catch (Exception ex) 
                        {
                            MonitorEvent("Error processing command: " + ex.Message);
                        }
                    }

                    // check for scheduled model match clear
                    if (scheduleSubstitutionClear)
                    {
                        // clear model matching
                        substitution?.Clear();
                        // reset
                        scheduleSubstitutionClear = false;
                    }

                    // check for scheduled model load - dispatched to its own background thread
                    // rather than run inline here, since Load()/Scan() can take many seconds
                    // (network fetches plus a full aircraft.cfg directory walk) and running it
                    // inside this lock would stall network/sim processing for the rest of DoWork,
                    // and block the UI thread's periodic refresh timers, which take the same lock
                    if (scheduleSubstitutionLoad && !substitutionLoadRunning)
                    {
                        // reset immediately so we don't dispatch this twice
                        scheduleSubstitutionLoad = false;
                        substitutionLoadRunning = true;
                        Task.Run(() =>
                        {
                            try
                            {
                                // load model matching
                                substitution?.Load();
                            }
                            catch (Exception ex)
                            {
                                MonitorEvent("Error during substitution load/scan: " + ex);
                            }
                            finally
                            {
                                // Load() calls Scan() when settingsScan is true, and Scan() calls Match()
                                // If Scan() was not called, we need to call Match() to load matching data from file
                                if (!settingsScan)
                                {
                                    scheduleSubstitutionMatch = true;
                                }
                                // both before the running flag drops, so ModelsReady never sees a gap
                                substitutionLoaded = true;
                                substitutionLoadRunning = false;
                            }
                        });
                    }

                    // check for scheduled model match
                    if (scheduleSubstitutionMatch)
                    {
                        // match model
                        substitution?.Match();
                        // reset
                        scheduleSubstitutionMatch = false;
                    }

                    // check for scheduled model match save
                    if (scheduleSubstitutionSave)
                    {
                        // save model matching
                        if ((bool)substitution ?. Save())
                        {
                            // monitor
                            MonitorEvent("Model matching saved");
                            // reset
                            scheduleSubstitutionSave = false;
                        }
                    }

                    // check for scheduled height adjustment load
                    if (scheduleHeightAdjustmentLoad)
                    {
                        // load (on the sim thread, which owns the adjustments)
                        PostToSim(() => sim?.LoadHeightAdjustments());
                        // reset
                        scheduleHeightAdjustmentLoad = false;
                    }

                    // check for scheduled model match save
                    if (scheduleHeightAdjustmentSave)
                    {
                        // save (on the sim thread, which owns the adjustments)
                        PostToSim(() => sim?.SaveHeightAdjustments());
                        // reset
                        scheduleHeightAdjustmentSave = false;
                    }
                }

                // get duration of work
                long duration = sw.ElapsedMilliseconds - start;
                // calculate sleep time
                long sleep = 5 - duration;

                // check for sleep
                if (sleep > 0)
                {
                    Thread.Sleep((int)sleep);
                }
            }
        }

        /// <summary>
        /// log an event
        /// </summary>
        /// <param name="s"></param>
        public void MonitorEvent(string s)
        {
            if (monitor != null)
            {
                // the monitor has its own lock, so logging never waits for conch
                monitor.Write(s);
            }
        }

        /// <summary>
        /// Occurrences of each distinct error so far, keyed by context, type and message
        /// </summary>
        readonly Dictionary<string, int> errorCounts = [];

        /// <summary>
        /// Times an error is logged with its stack before only its message is
        /// </summary>
        const int ERROR_STACK_LIMIT = 5;

        /// <summary>
        /// Log an exception with the type and stack, on one line. Each distinct error gets its stack
        /// only the first few times, so one that fails every frame cannot flood the log.
        /// </summary>
        /// <param name="ex">Exception</param>
        /// <param name="context">What was being done; the calling method when not given</param>
        public void MonitorError(Exception ex, string context = null, [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
        {
            context ??= caller;
            int count;
            lock (errorCounts)
            {
                string key = context + "|" + ex.GetType().FullName + "|" + ex.Message;
                errorCounts.TryGetValue(key, out count);
                errorCounts[key] = ++count;
            }
            if (count <= ERROR_STACK_LIMIT)
            {
                // ToString() includes the type, the message, the stack and any inner exceptions
                string detail = ex.ToString().Replace("\r", "").Replace("\n", " | ").Replace("   at ", "at ");
                MonitorEvent("ERROR - " + context + ": " + detail);
            }
            else
            {
                MonitorEvent("ERROR - " + context + ": " + ex.Message + " (" + count + " times, stack no longer logged)");
            }
        }

        /// <summary>
        /// log an event
        /// </summary>
        /// <param name="s"></param>
        public void MonitorNetwork(string s)
        {
            if (monitor != null && monitor.network)
            {
                // the monitor has its own lock, so logging never waits for conch
                monitor.Write(s);
            }
        }

        /// <summary>
        /// log an event
        /// </summary>
        /// <param name="s"></param>
        public void MonitorVariables(string s)
        {
            if (monitor != null && monitor.variables)
            {
                // the monitor has its own lock, so logging never waits for conch
                monitor.Write(s);
            }
        }

        /// <summary>
        /// Show UI messages
        /// </summary>
        public volatile string scheduleShowMessage = null;

        /// <summary>
        /// A short line for the status strip that goes by itself (how many models a scan found). Not a message: nothing has to be read or answered.
        /// </summary>
        public volatile string scheduleShowStatus = null;
        public volatile bool scheduleAskPlugin = false;

        /// <summary>
        /// Show message to the user
        /// </summary>
        /// <param name="message">Message</param>
        /// <param name="title">Title</param>
        public void ShowMessage(string message)
        {
            // monitor event
            MonitorEvent(message);
            // check if not showing message
            // schedule message
            scheduleShowMessage ??= message;
        }

        /// <summary>
        /// The message for a failed file or folder operation. Windows refuses a write in Documents with "access denied"
        /// also when the permissions are fine, if Controlled folder access or an antivirus blocks JoinFS (#214), so that
        /// case says where to look.
        /// </summary>
        public static string FileErrorMessage(Exception ex)
        {
            return ex is UnauthorizedAccessException ? ex.Message + Environment.NewLine + Environment.NewLine + Resources.Strings.WriteDenied : ex.Message;
        }

#region Airport

        /// <summary>
        /// Airport details
        /// </summary>
        public struct Airport
        {
            /// <summary>
            /// Latitude
            /// </summary>
            public float latitude;
            /// <summary>
            /// Longitude
            /// </summary>
            public float longitude;
            /// <summary>
            /// Elevation
            /// </summary>
            public short elevation;
        }

        /// <summary>
        /// List of airports
        /// </summary>
        public Dictionary<string, Airport> airportList = [];

        /// <summary>
        /// Get details of airports
        /// </summary>
        /// <param name="code">ICAO code</param>
        public void LoadAirportDetails()
        {
            try
            {
                // get resource
                using Stream data = new MemoryStream(Properties.Airports.AirportsData);
                // open reader
                BinaryReader reader = new(data);
                while (reader.PeekChar() != -1)
                {
                    // read code
                    string code = reader.ReadString();
                    // new airport
                    Airport airport = new()
                    {
                        // read details
                        latitude = reader.ReadSingle(),
                        longitude = reader.ReadSingle(),
                        elevation = reader.ReadInt16()
                    };
                    // check if airport entry exists
                    if (airportList.ContainsKey(code) == false)
                    {
                        // add airport to list
                        airportList.Add(code, airport);
                    }
                }
            }
            catch (Exception ex)
            {
                ShowMessage(ex.Message);
            }
        }

#endregion

        /// <summary>
        /// The first run with a user interface: X-Plane installs its plugin into the X-Plane folder it finds, and asks only when it
        /// finds none or the install fails
        /// </summary>
        public void HandleFirstRun()
        {
            if (Settings.Default.FirstRun)
            {
                Settings.Default.FirstRun = false;
#if XPLANE
                if (settingsNoSim == false)
                {
                    if (sim?.xplane != null)
                    {
                        sim.xplane.InstallPluginOrAsk();
                    }
                    else
                    {
                        scheduleAskPlugin = true;
                    }
                }
#endif
            }
        }

        /// <summary>
        /// Already attempted a used password
        /// </summary>
        public bool attempedUsedPassword = false;

        /// <summary>
        /// Join by user id
        /// </summary>
        /// <param name="uuid"></param>
        public void Join(uint uuid)
        {
            // leave existing network
            network.ScheduleLeave();
            // reset attempted used password
            attempedUsedPassword = false;
            // send out a request for the end point
            network.ScheduleJoinUser(uuid);
        }

        /// <summary>
        /// Join by end point
        /// </summary>
        /// <param name="endPoint"></param>
        public void Join(IPEndPoint endPoint)
        {
            // leave existing network
            network.ScheduleLeave();
            // reset attempted used password
            attempedUsedPassword = false;
            // join session
            network.ScheduleJoin(endPoint, 0);
        }

        /// <summary>
        /// Join by text
        /// </summary>
        /// <param name="addressText"></param>
        public void Join(string addressText)
        {
            // check for hub mode
            if (settingsHub)
            {
                // check for valid text
                if (addressText.Length > 0)
                {
                    lock (conch)
                    {
                        // convert address to end point
                        if (network.Bootstrap.MakeEndPoint(addressText, Network.DEFAULT_PORT, out IPEndPoint endPoint))
                        {
                            // submit hub
                            network.Hubs.ScheduleSubmitHub(endPoint);
                        }
                    }
                }
                // done
                return;
            }

#if !NO_GLOBAL
            // check for 
            if (addressText.Equals(Resources.Strings.Global))
            {
                // leave existing network
                network.ScheduleLeave();
                // schedule join
                network.ScheduleJoinGlobal();
                // finished
                return;
            }
#endif

            // check for uuid
            uint uuid = UserDirectory.MakeUuid(addressText);
            // check for valid uuid
            if (uuid != 0)
            {
                // join uuid
                Join(uuid);
                // done
                return;
            }

            // check for hub
            HubDirectory.Hub hub;
            // find address in the address book
            hub = network.Hubs.List.Find(h => h.name.Equals(addressText));
            // if hub found
            if (hub != null)
            {
                // join endpoint
                Join(hub.endPoint);
                // done
                return;
            }

            // check for entry
            AddressBook.AddressBookEntry entry;
            // find entry
            entry = addressBook.entries.Find(f => f.name.Equals(addressText));
            // if entry found
            if (entry != null)
            {
                // check for valid uuid
                if (entry.uuid != 0)
                {
                    // join uuid
                    Join(entry.uuid);
                    // done
                    return;
                }

                // an entry whose address did not resolve has no endpoint
                if (entry.endPoint.Port == 0 || entry.endPoint.Address.Equals(IPAddress.Any))
                {
                    MonitorEvent("Cannot join '" + addressText + "': its address is not an IP address, nor a host name that resolves to one");
                    return;
                }

                // join endpoint
                Join(entry.endPoint);
                // done
                return;
            }

            // an IP address (IPv4, or IPv6 in brackets) or a host name, with an optional port
            DialAddresses.Result dial;
            lock (conch)
            {
                dial = network.Bootstrap.Dial(addressText, Network.DEFAULT_PORT);
            }
            if (dial.Failure == DialAddresses.Failure.InvalidPort)
            {
                ShowMessage(Resources.Strings.InvalidPortPrefix + " '" + dial.BadPort + "'. " + Resources.Strings.InvalidPortSuffix);
                return;
            }
            if (dial.Failure == DialAddresses.Failure.None)
            {
                IPEndPoint first;
                lock (conch)
                {
                    // the same endpoint (and so the same dial list) the address book and the hub list use for this text
                    network.Bootstrap.MakeEndPoint(addressText, Network.DEFAULT_PORT, out first);
                }
                // join endpoint
                Join(first);
                // done
                return;
            }

            // failed
            ShowMessage(Resources.Strings.InvalidJoinAddress);
        }

        public void ToggleSimulator()
        {
            // check for sim
            if (sim != null)
            {
                // on the sim thread, which owns the connection
                PostToSim(() =>
                {
                    // check if simulator connected
                    if (sim.Connected || sim.Connecting)
                    {
                        sim.Close();
                    }
                    else
                    {
                        sim.Connect();
                    }
                });
            }
        }

        public void ToggleNetwork()
        {
            lock (conch)
            {
                // get connected state
                bool connected = network.Snapshot.State != SessionState.Unconnected;

                // check if user join scheduled
                if (network.scheduleJoinUser)
                {
                    // stop join
                    network.scheduleJoinUser = false;
                }
                else if (connected)
                {
                    // leave network
                    network.ScheduleLeave();
                }
                else
                {
                    // leave network
                    network.ScheduleLeave();
                    // create network
                    network.ScheduleCreate();
                }
            }
        }

        public void MonitorSessionDetails()
        {
            // check if connected
            if (network.Connected)
            {
                MonitorEvent("Session:");
                MonitorEvent("  ADDRESS NICKNAME CALLSIGN CONNECTED LATENCY AIRCRAFT OBJECTS VERSION SIMULATOR PROTOCOL");
                string line = " ";
                line += " " + network.LocalId;
                line += " " + settingsNickname;
                line += " " + network.Peers.GetLocalCallsign();
                line += " " + network.Connected;
                line += " " + 0.0f;
                line += " " + sim.View.FindAll(o => o is Sim.Aircraft && sim.IsBroadcast(o)).Count;
                line += " " + sim.View.FindAll(o => (o is Sim.Aircraft) == false && o.owner == Sim.Obj.Owner.Sim).Count;
                line += " " + version;
                line += " " + (sim != null ? sim.GetSimulatorName() : "");
                line += " " + "-"; // network (transport) protocol doesn't apply to the local node itself
                MonitorEvent(line);
                // for each node
                foreach (var node in network.Peers.Nodes)
                {
                    line = " ";
                    line += " " + node.Key;
                    line += " " + node.Value.nickname;
                    line += " " + network.Peers.GetNodeCallsign(node.Key);
                    line += " " + (network.Snapshot.Peer(node.Key)?.ReceiveEstablished ?? false);
                    line += " " + network.GetNodeRTT(node.Key);
                    line += " " + sim.View.FindAll(o => o.ownerNuid == node.Key && o is Sim.Aircraft).Count;
                    line += " " + sim.View.FindAll(o => o.ownerNuid == node.Key && (o is Sim.Aircraft) == false).Count;
                    line += " " + network.Peers.GetNodeVersion(node.Key);
                    line += " " + network.Peers.GetNodeSimulator(node.Key);
                    // network (transport) protocol indicator - distinct from the application
                    // GetNodeVersion above, as described by the protocol plugins
                    line += " " + (network.Snapshot.Peer(node.Key) is { } peerSnapshot ? peerSnapshot.LinkState.ToDisplay(peerSnapshot.Family) : "Pending");
                    MonitorEvent(line);
                }
                MonitorEvent("Total " + (1 + network.Peers.Nodes.Count) + " user(s)");
            }
            else
            {
                MonitorEvent("Session: " + Resources.Strings.NotConnected);
            }
        }

        public void MonitorAircraft(Sim.Aircraft aircraft)
        {
            // get user position
            Sim.Pos userPosition = sim ?. View.UserAircraft ?. Position;
            // get aircraft position
            Sim.Pos aircraftPosition = aircraft.Position;
            string distance = "-";
            string heading = "-";
            string altitude = "-";
            string speed;
            // check for user aircraft
            if (userPosition != null && aircraftPosition != null)
            {
                // get distance to aircraft
                double d = Vector.GeodesicDistance(aircraftPosition.geo.x, aircraftPosition.geo.z, userPosition.geo.x, userPosition.geo.z);
                // convert to nautical miles
                distance = (d * 0.00053995680346).ToString("N2");
            }

            // check for valid aircraft position
            if (aircraftPosition != null)
            {
                // set heading
                heading = Vector.HeadingDegrees(aircraftPosition.angles.y).ToString("D3");
                // set altitude
                altitude = (aircraftPosition.geo.y * Sim.FEET_PER_METRE).ToString("N0");
            }

            // check for mach approach
            speed = (Math.Sqrt(aircraft.netVelocity.linear.x * aircraft.netVelocity.linear.x + aircraft.netVelocity.linear.z * aircraft.netVelocity.linear.z) * 1.9438444925).ToString("N0");

            string line = " ";
            line += " " + aircraft.flightPlan.callsign;
            line += " " + network.Peers.GetNodeName(aircraft.ownerNuid);
            line += " " + distance + "nm";
            line += " " + heading;
            line += " " + altitude + "ft";
            line += " " + speed + "kt";
            line += " " + aircraft.ModelTitle;
            line += " " + sim.IsBroadcast(aircraft);
            MonitorEvent(line);
        }

        public void MonitorAircraftDetails()
        {
            // check if connected
            if (sim != null && sim.View.Connected)
            {
                MonitorEvent("Aircraft:");
                MonitorEvent("  CALLSIGN OWNER DISTANCE HEADING ALTITUDE SPEED SUBMODEL BROADCAST");

                // total aircraft
                int total = 0;
                // add user aircraft
                foreach (var obj in sim.View.Objects)
                {
                    if (obj.owner == Sim.Obj.Owner.Me)
                    {
                        MonitorAircraft(obj as Sim.Aircraft);
                        total++;
                    }
                }

                // add network aircraft
                foreach (var obj in sim.View.Objects)
                {
                    if (obj is Sim.Aircraft && obj.owner == Sim.Obj.Owner.Network)
                    {
                        // check for show ignored aircraft
                        if (Settings.Default.IncludeIgnoredAircraft || log.IgnoreNode(obj.ownerNuid) == false)
                        {
                            MonitorAircraft(obj as Sim.Aircraft);
                            total++;
                        }
                    }
                }

                // add recorder aircraft
                foreach (var obj in sim.View.Objects)
                {
                    if (obj is Sim.Aircraft && obj.owner == Sim.Obj.Owner.Recorder)
                    {
                        MonitorAircraft(obj as Sim.Aircraft);
                        total++;
                    }
                }

                // check for simulator aircraft
                if (Settings.Default.IncludeSimulatorAircraft)
                {
                    // add any other aircraft
                    foreach (var obj in sim.View.Objects)
                    {
                        if (obj is Sim.Aircraft && obj.owner == Sim.Obj.Owner.Sim)
                        {
                            // check for show ignored aircraft
                            if (Settings.Default.IncludeIgnoredAircraft || log.IgnoreName((obj as Sim.Aircraft).flightPlan.callsign) == false)
                            {
                                MonitorAircraft(obj as Sim.Aircraft);
                                total++;
                            }
                        }
                    }
                }

                MonitorEvent("Total " + total + " aircraft");
            }
            else
            {
                MonitorEvent("Aircraft: " + Resources.Strings.NotConnected);
            }
        }
    }

    static class Program
    {
        /// <summary>
        /// Cryptographically secure random number generator seeded with a key
        /// </summary>
        private class SeededCryptoRandom(int key)
        {
            private readonly byte[] seed = BitConverter.GetBytes(key);
            private int counter = 0;

            /// <summary>
            /// Generate a deterministic but cryptographically derived random number in range [0, maxValue)
            /// </summary>
            public int Next(int maxValue)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxValue);

                // Use HMACSHA256 to derive random value from seed and counter
                using var hmac = new HMACSHA256(seed);
                byte[] counterBytes = BitConverter.GetBytes(counter++);
                byte[] hash = hmac.ComputeHash(counterBytes);
                uint randomValue = BitConverter.ToUInt32(hash, 0);
                return (int)(randomValue % (uint)maxValue);
            }
        }

        public static string Code(string s, bool bToCode, int nKey)
        {
            if (s == null)
                return null;

            const char cLow = '!';
            const char cHigh = '~';

            const int nRange = (int)cHigh - cLow + 1;
            const string csCaesar = @"THEFIVBOXNGWZARDSJUMPQCKLY" + // Low to High, rearranged (will be nRange in length)
                                    @"mywaftvexdzoquipsblchngjrk" +
                                    @"1407329685" +
                                    @"!""#$%&'()*+,-./:;<=>?@" +
                                    @"[\]^_`{|}~";

            if (s.Length == 0)
                return s;

            StringBuilder sb = new(s);

            // find last valid char & trim ignored ones
            int nLast = sb.Length - 1;
            int nEnd = nLast;
            while (nEnd >= 0 && (sb[nEnd] < cLow || sb[nEnd] > cHigh))
                --nEnd;
            if (nEnd != nLast)
                sb.Remove(nEnd + 1, sb.Length - nEnd - 1);

            // find first valid char & trim ignored ones
            nLast = sb.Length - 1;
            int nStart = 0;
            while (nStart <= nLast && (sb[nStart] < cLow || sb[nStart] > cHigh))
                ++nStart;
            if (nStart != 0)
                sb.Remove(0, nStart);

            if (sb.Length == 0)
                return sb.ToString();

            nLast = sb.Length - 1;

            // if decoding, reverse-substitute
            int nChar;
            if (!bToCode)
            {
                for (int i = 0; i <= nLast; ++i)
                {
                    if (sb[i] < cLow || sb[i] > cHigh)
                        continue;

                    nChar = csCaesar.IndexOf(sb[i]);

                    if (nChar >= 0)
                        sb[i] = (char)((int)cLow + nChar);
                }
            }

            // mangle
            int nInc;
            int k;
            const int nPasses = 11;
            SeededCryptoRandom rnd = new(nKey);
            for (int j = 0; j < nPasses; ++j)
            {
                k = (bToCode) ? j : nPasses - j - 1;
                if ((k & 1) == 0)
                { nStart = nLast; nEnd = -1; nInc = -1; }   // from last downto first
                else
                { nStart = 0; nEnd = nLast + 1; nInc = 1; }   // from first upto last

                for (int i = nStart; i != nEnd; i += nInc)
                {
                    if (sb[i] < cLow || sb[i] > cHigh)
                        continue;

                    nChar = sb[i] - cLow;

                    if (bToCode)
                        nChar = nRange - 1 - nChar;

                    if (bToCode)
                        nChar += rnd.Next(nRange - 1);
                    else
                        nChar -= rnd.Next(nRange - 1);

                    if (nChar >= nRange)
                        nChar -= nRange;
                    else if (nChar < 0)
                        nChar += nRange;

                    if (!bToCode)
                        nChar = nRange - 1 - nChar;

                    sb[i] = (char)(nChar + cLow);
                }
            }

            // if encoding, substitute
            if (bToCode)
            {
                for (int i = 0; i <= nLast; ++i)
                {
                    if (sb[i] < cLow || sb[i] > cHigh)
                        continue;

                    nChar = sb[i] - cLow;

                    sb[i] = csCaesar[nChar];
                }
            }

            return sb.ToString();
        }

        //public class CookieAwareWebClient : WebClient
        //{
        //    private CookieContainer cookie = new CookieContainer();

        //    protected override WebRequest GetWebRequest(Uri address)
        //    {
        //        WebRequest request = base.GetWebRequest(address);
        //        if (request is HttpWebRequest)
        //        {
        //            (request as HttpWebRequest).CookieContainer = cookie;
        //        }
        //        return request;
        //    }
        //}

#if !CONSOLE
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool AttachConsole(int processId);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        const uint MB_ICONERROR = 0x10;
#endif

        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            // a conversion of old recordings needs neither the application nor a simulator (docs/recording/jfs2/recorder-v2-design.md section 8)
            if (JoinFS.Recording.Jfs2Convert.FilesOf(Environment.GetCommandLineArgs()[1..]) is { } convertFiles)
            {
#if !CONSOLE
                // a windowed program has no console of its own: write to the one that started it
                AttachConsole(-1);
#endif
                Environment.Exit(JoinFS.Recording.Jfs2Convert.Run(convertFiles, Console.Out));
            }

            Main main = new();

            // log any unhandled exception before the process dies, instead of silently vanishing with
            // no trace at all - confirmed no handler existed before this. Covers two distinct ways an
            // exception can otherwise go unlogged: a genuinely fatal unhandled exception on any thread, and
            // one from a fire-and-forget Task.Run that's never awaited/observed (which, unlike the first,
            // doesn't even crash the process by default - it just silently disappears). The UI thread's
            // are logged by UiHost.
            AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
            {
                main.MonitorEvent("FATAL unhandled exception (terminating=" + e.IsTerminating + "): " + (e.ExceptionObject as Exception)?.ToString());
            };
            TaskScheduler.UnobservedTaskException += (sender, e) =>
            {
                main.MonitorEvent("Unobserved background task exception: " + e.Exception);
                e.SetObserved();
            };

            // check for gui
            if (main.settingsNoGui)
            {
                // continue until shutdown
                while (main.shutdown == null)
                {
#if CONSOLE
                    // check if background is not set
                    if (main.settingsBackground == false)
                    {
                        ConsoleKeyInfo info = Console.ReadKey(true);
                        if (info.Modifiers == 0 && info.Key == ConsoleKey.Escape) main.shutdown = "Shutting Down...";
                        else if (info.Modifiers == 0 && info.Key == ConsoleKey.S) main.MonitorSessionDetails();
                        else if (info.Modifiers == 0 && info.Key == ConsoleKey.A) main.MonitorAircraftDetails();
                        else if (info.Modifiers == ConsoleModifiers.Control && info.Key == ConsoleKey.N) main.ToggleNetwork();
                        else if (info.Modifiers == ConsoleModifiers.Control && info.Key == ConsoleKey.S) main.ToggleSimulator();
                        else if (info.Modifiers == ConsoleModifiers.Control && info.Key == ConsoleKey.Q) main.substitution ?. Scan(true);
                    }
                    else
                    {
                        // Background mode has no key input to block on, so without a sleep this
                        // loop spins and pegs a CPU core (30% util down to 3% at the 100ms default).
                        // Only shutdown responsiveness is affected - aircraft syncing runs on the
                        // work thread (DoWork) at its own 5ms cadence and is not touched by this.
                        // Use --backgrounddelay 0 to spin uninterrupted.
                        if (main.settingsBackgroundDelay > 0)
                        {
                            Thread.Sleep(main.settingsBackgroundDelay);
                        }
                    }
#else
                    // sleep
                    Thread.Sleep(100);
#endif
                }
            }
#if !CONSOLE
            else if (main.shutdown == null)
            {
                main.HandleFirstRun();
                // the user interface, on this thread; returns when its window is closed
                JoinFS.Live.NewUiLauncher.Run(main);
            }
            else if (main.startupError != null)
            {
                // without this the process just vanishes, and the error is only in the log (#214)
                MessageBoxW(IntPtr.Zero, Resources.Strings.StartupFailed + Environment.NewLine + Environment.NewLine + main.startupError
                    + Environment.NewLine + Environment.NewLine + string.Format(Resources.Strings.LogFolder, main.storagePath), "JoinFS", MB_ICONERROR);
            }
#endif

            // check for message
            if (main.shutdown != null && main.shutdown.Length > 0)
            {
                // monitor
                main.MonitorEvent(main.shutdown);
            }

            main.Close();
        }
    }
}

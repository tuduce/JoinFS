using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace JoinFS
{
    public partial class WebhookService
    {
        /// <summary>A frequency in MHz as both bodies write it. Outside the <c>#if</c>, so the tests see it.</summary>
        internal static string FormatFreq(float value) => value == 0 ? "" : value.ToString("F3");
    }

#if CONSOLE
    public partial class WebhookService
    {
        readonly Main main;

        readonly uint vuidCom1;
        readonly uint vuidCom2;

        readonly Dictionary<Guid, (string com1, string com2)> _previous = [];

        static readonly HttpClient _http = new();

        readonly AtisWebhookFeed atisFeed = new();
        // null when the method carries no body
        readonly LatestBodySender atisSender;

        public WebhookService(Main main)
        {
            this.main = main;
            vuidCom1 = VariableMgr.CreateVuid("com active frequency:1");
            vuidCom2 = VariableMgr.CreateVuid("com active frequency:2");

            if (main.settingsComsWebhookMethod.Equals("GET", StringComparison.OrdinalIgnoreCase))
            {
                main.monitor.Write("Webhook: GET sends no body, so the ATIS stations are not sent. Use --comswebhookmethod PUT, POST or PATCH");
            }
            else
            {
                atisSender = new LatestBodySender(Send);
            }
        }

        public void DoWork()
        {
            // apart, so that a failure of one does not hold the other back
            Guarded(ComsUpdate);
            Guarded(AtisUpdate);
        }

        void Guarded(Action work)
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                // never let the webhook feed the work-thread failure streak (Program.cs
                // escalates 5 throws in 5 s to a full shutdown) - but never swallow it silently
                // either: logs regardless of the websocketlog setting (no silent errors).
                main.monitor.Write($"Webhook DoWork error: {ex.Message}");
            }
        }

        void AtisUpdate()
        {
            if (atisSender == null) return;
            AtcSession atc = main.network.Atc;
            atisSender.Pump(atisFeed.Tick(main.ElapsedTime, atc.Atis, atc.AtisVersion));
        }

        void ComsUpdate()
        {
            // collect changed aircraft inside the conch lock
            List<object> changed = null;

            if (main.sim != null)
            {
                foreach (var obj in main.sim.View.Objects)
                {
                    if (obj is not Sim.Aircraft aircraft) continue;

                    Guid guid = main.network.Peers.GetAircraftIdentityGuid(aircraft.ownerNuid, aircraft.netId, aircraft.simId);

                    string com1 = "", com2 = "";
                    if (aircraft.variableSet != null)
                    {
                        com1 = FormatFreq(aircraft.variableSet.GetFrequency(vuidCom1));
                        com2 = FormatFreq(aircraft.variableSet.GetFrequency(vuidCom2));
                    }

                    if (com1.Length == 0 && com2.Length == 0) continue;

                    bool existed = _previous.TryGetValue(guid, out var prev);
                    bool changed_ = !existed || prev.com1 != com1 || prev.com2 != com2;

                    _previous[guid] = (com1, com2);

                    // only fire on actual change (skip first-seen entries)
                    if (existed && changed_)
                    {
                        changed ??= [];
                        changed.Add(new
                        {
                            callsign = aircraft.flightPlan.callsign,
                            nickname = main.network.Peers.GetNodeName(aircraft.ownerNuid),
                            com1,
                            com2
                        });
                    }
                }
            }

            if (changed == null) return;

            _ = Send(JsonConvert.SerializeObject(new { comsupdate = changed }));
        }

        /// <summary>Sends a body off the app thread. The task never fails: a failure goes to the monitor log.</summary>
        Task Send(string json)
        {
            // capture locals for the async task
            string uri = main.settingsComsWebhookUri;
            string method = main.settingsComsWebhookMethod.ToUpperInvariant();
            bool log = main.settingsWebSocketLog;

            return Task.Run(async () =>
            {
                try
                {
                    if (log)
                        main.monitor.Write($"Webhook {method} {uri}\n{json}");

                    var content = new StringContent(json, Encoding.UTF8, "application/json");
                    HttpResponseMessage response = method switch
                    {
                        "POST"  => await _http.PostAsync(uri, content),
                        "PATCH" => await _http.PatchAsync(uri, content),
                        "GET"   => await _http.GetAsync(uri),
                        _       => await _http.PutAsync(uri, content)
                    };
                    if (log)
                        main.monitor.Write($"Webhook {method} {uri} → {(int)response.StatusCode}");
                }
                catch (Exception ex)
                {
                    // a real delivery failure, not routine chatter - no silent errors
                    main.monitor.Write($"Webhook error: {ex.Message}");
                }
            });
        }
    }
#endif
}

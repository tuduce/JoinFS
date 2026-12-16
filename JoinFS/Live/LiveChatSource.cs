using System;
using System.Collections.Generic;
using System.Linq;
using JoinFS.Fsd;
using JoinFS.UI.Localization;
using JoinFS.UI.Models;
using JoinFS.UI.Services;

namespace JoinFS.Live
{
    /// <summary>
    /// The chat of the session, from <c>main.notes</c>: what the pilots post on the session channel, kept there for three hours, and what
    /// is posted by sending. The "." commands are answered here and never leave: their lines are kept for an hour, as the old session
    /// window kept them. What counts as new for the dot is what others said since the chat was last looked at.
    /// </summary>
    class LiveChatSource : IChatSource
    {
        /// <summary>How long the answer to a command stays, in seconds</summary>
        const double COMMAND_LINE_LIFE = 3600.0;

        /// <summary>The least time between two messages, in seconds. It keeps a held key from flooding the session.</summary>
        const double SEND_INTERVAL = 1.0;

        readonly Main main;

        /// <summary>The answers to commands, with when they were given. Only the UI thread touches them.</summary>
        readonly List<ChatMessage> commandLines = [];

        /// <summary>The clock time of ElapsedTime zero. Fixed once, so that a line keeps the same time of day every time it is read.</summary>
        readonly DateTime clockAtZero;

        double lastSend = double.NegativeInfinity;
        double lastRead = 0.0;

        public LiveChatSource(Main main)
        {
            this.main = main;
            clockAtZero = DateTime.Now.AddSeconds(-main.ElapsedTime);
        }

        public bool IsConnected => main.network.Connected;

        public bool CanSend => IsConnected && main.ElapsedTime - lastSend >= SEND_INTERVAL;

        public IReadOnlyList<ChatMessage> GetMessages()
        {
            List<ChatMessage> lines = [];

            // the answers to commands that have not yet expired
            commandLines.RemoveAll(line => main.ElapsedTime - line.Time > COMMAND_LINE_LIFE);
            lines.AddRange(commandLines);

            if (IsConnected)
            {
                lock (main.conch)
                {
                    foreach (var userNotes in main.notes.userNotesList)
                    {
                        // what an ignored pilot says is not shown
                        Guid guid = userNotes.Key;
                        if (main.log.IgnoreNode(ref guid))
                        {
                            continue;
                        }

                        foreach (var note in userNotes.Value.commsList)
                        {
                            // empty notes are only there to take the place of ones that ended
                            if (note.Value.text.Length > 0 && note.Value.channel == Notes.SESSION_CHANNEL)
                            {
                                lines.Add(new ChatMessage(userNotes.Value.uniqueNickname, note.Value.text, userNotes.Value.callsign, note.Value.time,
                                    IsOwn: userNotes.Key == main.guid, At: clockAtZero.AddSeconds(note.Value.time)));
                            }
                        }
                    }
                }
            }

            // oldest first
            lines.Sort((a, b) => a.Time.CompareTo(b.Time));
            return lines;
        }

        public void Send(string text)
        {
            if (text.Length == 0)
            {
                return;
            }

            if (text[0] == '.')
            {
                Command(text);
                return;
            }

            lock (main.conch)
            {
                // only to a session
                if (main.network.Connected)
                {
                    main.notes.PostCommsNote(Notes.SESSION_CHANNEL, text);
                }
            }
            lastSend = main.ElapsedTime;
        }

        /// <summary>
        /// A line that starts with "." asks JoinFS, not the session: <c>.help</c> and <c>.atis</c>.
        /// </summary>
        void Command(string text)
        {
            string[] words = text.Split(' ', 2);
            if (text.Equals(".help", StringComparison.OrdinalIgnoreCase))
            {
                Answer([
                    Loc.T("Command list:"),
                    Loc.T(".help - Show the command list"),
                    Loc.T(".atis [airport or callsign] - Show an ATIS of the session"),
                ]);
            }
            else if (words[0].Equals(".atis", StringComparison.OrdinalIgnoreCase))
            {
                Answer(Atis(words.Length > 1 ? words[1] : ""));
            }
            else
            {
                Answer([Loc.F("Unknown command, '{0}'", text)]);
            }
        }

        /// <summary>Adds lines of JoinFS's own. Each gets a time of its own, which keeps them in this order.</summary>
        void Answer(IReadOnlyList<string> lines)
        {
            double now = main.ElapsedTime;
            for (int i = 0; i < lines.Count; i++)
            {
                commandLines.Add(new ChatMessage("", lines[i], Time: now + i * 0.000001, IsLocal: true));
            }
        }

        /// <summary>
        /// The answer to <c>.atis</c> (docs/ATC/atis-plan.md §4.5): without an argument one line per station, else each station
        /// that matches with its text.
        /// </summary>
        List<string> Atis(string argument)
        {
            IReadOnlyList<AtcAtisEntry> atis;
            lock (main.conch)
            {
                atis = main.network.Atc.Atis;
            }

            string wanted = AtisQuery.Normalize(argument);
            IReadOnlyList<AtcAtisEntry> found = AtisQuery.Find(atis, wanted);
            List<string> lines = [];
            if (wanted.Length == 0)
            {
                lines.Add(found.Count == 0 ? Loc.T("No ATIS in the session.") : Loc.T("ATIS in the session:"));
                foreach (AtcAtisEntry entry in found)
                {
                    lines.Add(Header(entry));
                }
                return lines;
            }

            if (found.Count == 0)
            {
                lines.Add(AtisQuery.IsAirport(wanted) ? Loc.F("No ATIS for {0} in the session.", wanted) : Loc.F("No ATIS {0} in the session.", wanted));
            }
            foreach (AtcAtisEntry entry in found)
            {
                IReadOnlyList<string> text = AtisQuery.Lines(entry.Text);
                if (text.Count == 0)
                {
                    lines.Add(Loc.F("{0}: no ATIS text received", Header(entry)));
                    continue;
                }
                lines.Add(Header(entry));
                lines.AddRange(text.Take(AtisQuery.MaxLines));
                if (text.Count > AtisQuery.MaxLines)
                {
                    lines.Add(Loc.F("{0} more lines not shown", text.Count - AtisQuery.MaxLines));
                }
            }
            return lines;
        }

        /// <summary>"LSZH_ATIS 128.525 information B", without what the station does not have.</summary>
        static string Header(AtcAtisEntry entry)
        {
            string header = entry.Callsign;
            if (entry.FrequencyKhz > 0)
            {
                header += " " + FsdFrequency.ToMegahertz(entry.FrequencyKhz);
            }
            if (entry.Letter.Length > 0)
            {
                header += " " + Loc.F("information {0}", entry.Letter);
            }
            return header;
        }

        public bool HasUnread
        {
            get
            {
                if (!IsConnected)
                {
                    return false;
                }

                lock (main.conch)
                {
                    foreach (var userNotes in main.notes.userNotesList)
                    {
                        // what you said yourself, and what an ignored pilot said, is not news
                        Guid guid = userNotes.Key;
                        if (guid == main.guid || main.log.IgnoreNode(ref guid))
                        {
                            continue;
                        }

                        foreach (var note in userNotes.Value.commsList)
                        {
                            if (note.Value.text.Length > 0 && note.Value.channel == Notes.SESSION_CHANNEL && note.Value.time > lastRead)
                            {
                                return true;
                            }
                        }
                    }
                }
                return false;
            }
        }

        public double ReadUpTo => lastRead;

        public int Arrivals => main.notes.liveSessionArrivals;

        public void MarkRead() => lastRead = main.ElapsedTime;
    }
}

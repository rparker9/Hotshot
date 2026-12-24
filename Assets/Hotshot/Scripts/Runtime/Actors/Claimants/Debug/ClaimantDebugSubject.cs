using Unity.Netcode;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// A claimant in the debug overlay (F3). ClaimantMotor registers one when it spawns, on every machine.
    ///  - Tag: what it's doing (colour = urge) and its state, and its size: Feed DRAGGING ×1.0. A client, with no mind
    ///    to read, shows its situation instead.
    ///  - Sheet: body (biomass, health, tentacles), and on the host its mind: mood, every urge's want, what it's after,
    ///    its route. Actions (host): Kill, Knock down, Feed +20, Starve.
    ///  - Lines (host): to what it's after (food green, a person red, else its goal grey) and its route ahead (cyan).
    ///  - Console target (IConsoleTarget): type claimant.
    /// </summary>
    public sealed class ClaimantDebugSubject : IConsoleTarget
    {
        private readonly ClaimantMotor _motor;
        private readonly ClaimantMind _mind;
        private readonly ClaimantMass _body;
        private readonly ClaimantBiomass _biomass;
        private readonly Health _health;

        public ClaimantDebugSubject(ClaimantMotor motor)
        {
            _motor = motor;
            _mind = motor.GetComponent<ClaimantMind>();
            _body = motor.GetComponent<ClaimantMass>();
            _biomass = motor.GetComponent<ClaimantBiomass>();
            _health = motor.GetComponent<Health>();
        }

        public string DebugKind => "Claimants";
        public string DebugName => $"Claimant {_motor.NetworkObjectId}";
        public bool DebugAlive => _motor != null && _motor.IsSpawned && _body != null;
        public Vector3 DebugAnchor => _body.transform.position + Vector3.up * (_body.Radius + 0.6f);

        private bool HasMind => _mind != null && _motor.IsServer;
        private bool Dead => _motor.Situation == ClaimantSituation.Dead;

        // ============================================================
        // TAG
        // ============================================================

        public void DebugTag(DebugTag tag)
        {
            if (Dead)
            {
                tag.Set($"DEAD  ×{_body.Scale:0.0}", DebugStyle.Neutral);
                return;
            }
            if (_body.IsStunned)
            {
                tag.Set($"STUNNED  ×{_body.Scale:0.0}", DebugStyle.Warn);
                return;
            }
            if (!HasMind)
            {
                tag.Set($"{_motor.Situation}  ×{_body.Scale:0.0}", DebugStyle.Neutral);
                return;
            }
            string urge = _mind.Current != null ? _mind.Current.GetType().Name : "—";
            tag.Set($"{urge}{State()}  ×{_body.Scale:0.0}", UrgeColour(urge));
        }

        private string State()
        {
            if (_mind.Current is Feed { IsEating: true }) return " EATING";
            if (_biomass != null && _biomass.Dragging) return " DRAGGING";
            if (_body.Stuck > 0.4f) return " STUCK";
            if (_body.Routing) return " ROUTING";
            return "";
        }

        // ============================================================
        // SHEET
        // ============================================================

        public void DebugSheet(DebugSheet sheet)
        {
            ClaimantProfile profile = _motor.Profile;
            sheet.Status($"{_motor.Situation}   holding {_body.Holding} (truck {_body.HoldingVehicle})", DebugStyle.Text);

            sheet.Section("Body");
            if (_biomass != null)
                sheet.Bar("Biomass", _biomass.Amount, profile.growth.maxBiomass,
                          $"{_biomass.Amount:0.0}  size ×{_body.Scale:0.00}", DebugStyle.Ok);
            if (_health != null)
                sheet.Bar("Health", _health.Current, _health.Max, $"{_health.Current:0} / {_health.Max:0}", DebugStyle.Bad);
            if (_body.TryGetComponent(out Hotshot.World.Elements elements)) elements.DebugRows(sheet);

            int nails = _body.Nails(out float strain);   // host only: the others don't know the strain
            if (nails > 0) sheet.Bar("Nailed", strain, 1f, $"{nails}, tearing {strain:0.00}", DebugStyle.Warn);

            sheet.Section("Mind");
            if (sheet.HostOnly("Mind"))
            {
                sheet.Bar("Tentacles", _mind.Wounds.TentaclesLeft, ClaimantJobs.Most,
                          $"{_mind.Wounds.TentaclesLeft} / {_mind.Growth.Target} wanted", DebugStyle.Neutral);
                sheet.Bar("Hunger", _mind.Feelings.Hunger, 1f, $"{_mind.Feelings.Hunger:0.00}", DebugStyle.Ok);
                float fleeAt = _mind.Traits.FleeAt(_mind.Current is Feed { IsEating: true });
                sheet.Bar("Fear", _mind.Feelings.Fear, 1f, $"{_mind.Feelings.Fear:0.00}  flees at {fleeAt:0.00}",
                          DebugStyle.Warn, fleeAt);
                sheet.Bar("Smarts", _mind.Traits.Intelligence, 1f, $"{_mind.Traits.Intelligence:0.00}", DebugStyle.Neutral);
                sheet.Bar("Aggression", _mind.Traits.Aggression, 1f, $"{_mind.Traits.Aggression:0.00}", DebugStyle.Bad);

                sheet.Section("Wants (strongest wins)");
                for (int i = 0; i < _mind.UrgeCount; i++)
                {
                    string name = _mind.UrgeName(i);
                    bool current = _mind.Current != null && _mind.Current.GetType().Name == name;
                    float want = _mind.WantOf(i);
                    sheet.Bar(current ? "> " + name : name, want, 1.5f, $"{want:0.00}", UrgeColour(name));
                }

                sheet.Section("After");
                AfterRows(sheet);
            }

            sheet.Button("Kill", () => Kill(), hostOnly: true);
            sheet.Button("Knock down", () => KnockDown(), hostOnly: true);
            sheet.Button("Feed +20", () => _biomass.ServerAdd(20f), hostOnly: true);
            sheet.Button("Starve", () => _mind.Feelings.Fed(-1f), hostOnly: true);   // Fed takes hunger away: -1 fills it
        }

        private void AfterRows(DebugSheet sheet)
        {
            Vector3 here = _body.transform.position;
            if (_mind.Current is Feed { Target: not null } feed)
            {
                float danger = _mind.Senses.Danger(feed.Target);
                sheet.Row("Food", $"{feed.Target.name}, {Vector3.Distance(here, feed.Target.Center):0} m", DebugStyle.Ok);
                sheet.Row("Left", $"{feed.Target.Biomass:0} biomass");
                sheet.Row("Score", $"{feed.Score:0.00}  danger {danger:0.00} ({_mind.Traits.Judge(danger):0.00})");
            }
            else if (_motor.Prey != null)
                sheet.Row("Person", $"{_motor.Prey.name}, {Vector3.Distance(here, _motor.Prey.transform.position):0} m",
                          DebugStyle.Bad);
            else
                sheet.Row("Goal", $"{_motor.Goal.Kind}, {Vector3.Distance(here, _body.Goal):0} m");

            sheet.Row("Route", _body.Routing ? $"round, {_body.Route.Count} steps ahead" : "straight",
                      _body.Routing ? DebugStyle.Route : (Color?)null);
        }

        private void ServerKill()
        {
            _health.ServerApplyDamage(new DamageInfo
            {
                Amount = _health.Current + 1f, Point = _body.transform.position, Direction = Vector3.down,
            });
        }

        public TargetResult KnockDown()
        {
            Vector2 flat = Random.insideUnitCircle.normalized * 3f;
            Vector3 launch = new Vector3(flat.x, 6f, flat.y);
            _body.ServerPush(launch, _body.Center, ForceMode.VelocityChange, knockDown: true);
            return TargetResult.Did("knocked down");
        }

        public TargetResult Stun(float seconds)
        {
            if (Dead) return TargetResult.Skip("dead");
            _body.ServerStun(seconds);
            return TargetResult.Did("stunned");
        }

        // ============================================================
        // CONSOLE (host)
        // ============================================================

        public string TargetType => ConsoleTypes.Claimant;
        public NetworkObject TargetObject => _motor.NetworkObject;
        public Vector3 TargetPosition => _body.transform.position;
        public Vector3 TargetArrival => _body.transform.position + Vector3.up * (_body.Radius + 1.5f);   // on top of it

        public TargetResult Remove()
        {
            _motor.NetworkObject.Despawn(true);
            return TargetResult.Did("removed");
        }

        public TargetResult Kill()
        {
            if (_health == null) return TargetResult.Skip("no Health");
            if (_health.IsDead) return TargetResult.Skip("already dead");
            ServerKill();
            return TargetResult.Did("killed");
        }

        /// <summary>Lets go of everything first, so its holds don't drag it back.</summary>
        public TargetResult Teleport(Vector3 to)
        {
            Rigidbody body = _body.Body;
            if (body == null) return TargetResult.Skip("no body yet");
            _body.ServerShakeOff(Vector3.zero);
            Vector3 centre = to + Vector3.up * _body.Radius;
            body.position = centre;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            _body.transform.position = centre;
            return TargetResult.Did("moved");
        }

        public TargetResult Flip() => TargetResult.Skip("not a vehicle");
        public TargetResult Give(string what) => TargetResult.Skip("not a character");

        // ============================================================
        // LINES
        // ============================================================

        public void DebugLines(DebugLines lines)
        {
            if (!HasMind || Dead) return;
            Vector3 from = _body.transform.position;
            if (_mind.Current is Feed { Target: not null } feed) lines.Line(from, feed.Target.Center, DebugStyle.Ok);
            else if (_mind.Current is Fight && _motor.Prey != null)
                lines.Line(from, _motor.Prey.transform.position + Vector3.up, DebugStyle.Bad);
            else lines.Line(from, _body.Goal, new Color(1f, 1f, 1f, 0.35f));
            if (_body.Routing && _body.Route.Count > 0) lines.Path(from, _body.Route, DebugStyle.Route);
        }

        private static Color UrgeColour(string urge) => urge switch
        {
            nameof(Feed) => DebugStyle.Ok,
            nameof(Fight) => DebugStyle.Bad,
            nameof(Flee) => DebugStyle.Warn,
            _ => DebugStyle.Neutral,
        };
    }
}

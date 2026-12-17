using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// A vehicle in the debug overlay (F3). Vehicle registers one when it spawns, on every machine.
    ///  - Tag: its speed, and WRECKED or TIPPED when they're true: Truck 14 m/s.
    ///  - Sheet: damage (synced, so live everywhere), then what the server simulates: control, body, the last impact
    ///    and each wheel. The host reads it live; a client asks for snapshots only while the sheet is on screen
    ///    (Vehicle.WantDebugSnapshots). Actions (host): Flip upright, To me (in front of the camera).
    /// </summary>
    public sealed class VehicleDebugSubject : IDebugSubject
    {
        private const float TippedAngle = 60f;   // degrees from upright: the tag says TIPPED (any machine)

        private readonly Vehicle _vehicle;
        private Vector3 _lastPosition;
        private float _lastTime = -1f, _speed;

        public VehicleDebugSubject(Vehicle vehicle) => _vehicle = vehicle;

        public string DebugKind => "Vehicles";
        public string DebugName => _vehicle.name.Replace("(Clone)", "");
        public bool DebugAlive => _vehicle != null && _vehicle.IsSpawned;
        public Vector3 DebugAnchor => _vehicle.transform.position + Vector3.up * 2.6f;

        // ============================================================
        // TAG
        // ============================================================

        public void DebugTag(DebugTag tag)
        {
            MeasureSpeed();
            VehicleDamage damage = _vehicle.Damage;
            if (damage != null && damage.IsWrecked) tag.Set($"WRECKED  {_speed:0} m/s", DebugStyle.Bad);
            else if (Vector3.Angle(_vehicle.transform.up, Vector3.up) > TippedAngle) tag.Set($"TIPPED  {_speed:0} m/s", DebugStyle.Warn);
            else tag.Set($"{_speed:0} m/s", DebugStyle.Vehicle);
        }

        /// <summary>From how far it moved since last asked: works on every machine (clients' bodies are kinematic).</summary>
        private void MeasureSpeed()
        {
            float now = Time.time;
            Vector3 here = _vehicle.transform.position;
            if (_lastTime >= 0f && now > _lastTime)
                _speed = Mathf.Lerp(_speed, (here - _lastPosition).magnitude / (now - _lastTime), 0.3f);
            _lastPosition = here;
            _lastTime = now;
        }

        // ============================================================
        // SHEET
        // ============================================================

        public void DebugSheet(DebugSheet sheet)
        {
            _vehicle.WantDebugSnapshots();
            VehicleDebugSnapshot? snap = null;
            string source;
            if (_vehicle.IsServer)
            {
                snap = _vehicle.BuildDebugSnapshot();
                source = "host, live";
            }
            else
            {
                snap = _vehicle.LastDebugSnapshot;
                source = snap.HasValue ? $"from host, {Time.unscaledTime - _vehicle.LastDebugReceiveTime:0.0}s ago" : "waiting for host";
            }

            if (snap.HasValue)
            {
                VehicleDebugSnapshot s = snap.Value;
                sheet.Status($"{s.ForwardSpeed:0.0} m/s ({s.ForwardSpeed * 3.6f:0} km/h)   wheels {s.WheelsGrounded}/{s.Wheels?.Length ?? 0}",
                             DebugStyle.Vehicle);
            }
            else sheet.Status(source, DebugStyle.Dim);

            DamageRows(sheet, _vehicle.Damage);
            if (snap.HasValue) SnapshotRows(sheet, snap.Value);
            sheet.Row("Data", source, DebugStyle.Dim);

            sheet.Button("Flip upright", FlipUpright, hostOnly: true);
            sheet.Button("To me", ToMe, hostOnly: true);
        }

        /// <summary>Synced, so live on every machine.</summary>
        private static void DamageRows(DebugSheet sheet, VehicleDamage damage)
        {
            sheet.Section("Damage");
            if (damage == null || damage.Health == null)
            {
                sheet.Row("Damage", "no VehicleDamage", DebugStyle.Bad);
                return;
            }
            sheet.Bar("Health", damage.Health.Current, damage.Health.Max,
                      damage.IsWrecked ? "WRECKED" : $"{damage.Health.Current:0} / {damage.Health.Max:0}",
                      damage.IsWrecked ? DebugStyle.Bad : DebugStyle.Ok);
            sheet.ColumnsHeader("Zone", "Front", "Rear", "Left", "Right");
            sheet.Columns(null, "condition", Zone(damage, VehicleZone.Front), Zone(damage, VehicleZone.Rear),
                          Zone(damage, VehicleZone.Left), Zone(damage, VehicleZone.Right));
            sheet.Row("Engine", $"{damage.EnginePower:0.00} power, {damage.SteerPull:0.00} pull");
            VehicleLights lights = damage.GetComponent<Vehicle>() is Vehicle v ? v.GetModule<VehicleLights>() : null;
            sheet.Row("Marks", $"{damage.Dents.Count} dents, {damage.Holes.Count} holes" +
                               (lights != null ? $", lights {lights.BrokenCount}/{lights.LightCount} out" : ""));
        }

        private static string Zone(VehicleDamage damage, VehicleZone zone) => $"{damage.Condition(zone):0.00}";

        private static void SnapshotRows(DebugSheet sheet, in VehicleDebugSnapshot s)
        {
            sheet.Section("Control");
            sheet.Row("Source", s.ControlSource.ToString());
            sheet.Row("Input", $"thr {s.Controls.Throttle:0.00} str {s.Controls.Steer:0.00} brk {s.Controls.Brake:0.00}");
            sheet.Row("Axle", $"{s.State.SteerAngle:0.0}°, brake {s.State.Brake:0.00}");

            sheet.Section("Body");
            sheet.Row("Mass", $"{s.Mass:0} kg, |v| {s.Velocity.magnitude:0.0} m/s");
            sheet.Row("Tilt", $"{s.TiltAngle:0.0}°" + (s.Tipped ? "  TIPPED" : "") + (s.IsStuck ? "  STUCK" : ""),
                      s.Tipped || s.IsStuck ? DebugStyle.Bad : (Color?)null);

            sheet.Section("Last impact");
            if (s.HasImpact)
            {
                string mass = s.ImpactOtherMass > 0f ? $"{s.ImpactOtherMass:0} kg" : "static";
                sheet.Row("With", $"{s.ImpactWith} ({mass})");
                sheet.Row("Hit", $"{s.ImpactSpeed:0.0} m/s, closing {s.ImpactClosing:0.0}, {s.ImpactImpulse:0} N·s");
                sheet.Row("When", $"{s.ServerTime - s.ImpactTime:0.0}s ago");
            }
            else sheet.Row("With", "none yet");

            sheet.Section("Wheels (D driven, B brake)");
            if (s.Wheels == null || s.Wheels.Length == 0)
            {
                sheet.Row("Wheels", "none", DebugStyle.Bad);
                return;
            }
            sheet.ColumnsHeader("Wheel", "Load", "Slip", "Side", "Drive");
            foreach (WheelDebugInfo w in s.Wheels)
            {
                string name = $"{w.Name} {(w.Driven ? "D" : "")}{(w.Braked ? "B" : "")}";
                Color? colour = !w.Grounded ? DebugStyle.Bad : Mathf.Abs(w.SlipSpeed) > 0.3f ? DebugStyle.Warn : (Color?)null;
                sheet.Columns(colour, name, w.Grounded ? $"{w.Load:0}" : "air", $"{w.SlipSpeed:0.00}",
                              $"{w.SideForce:0}", $"{w.DriveForce:0}");
            }
        }

        // ============================================================
        // ACTIONS (host)
        // ============================================================

        private void FlipUpright()
        {
            Rigidbody body = _vehicle.Body;
            Vector3 flat = Vector3.ProjectOnPlane(_vehicle.transform.forward, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position += Vector3.up * 1.5f;
            body.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
        }

        /// <summary>Upright, on the ground 8 m in front of the camera.</summary>
        private void ToMe()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 flat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            flat.Normalize();
            Vector3 spot = cam.transform.position + flat * 8f;
            if (Physics.Raycast(spot + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore))
                spot = hit.point;
            Rigidbody body = _vehicle.Body;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = spot + Vector3.up * 1.5f;
            body.rotation = Quaternion.LookRotation(Vector3.Cross(flat, Vector3.up), Vector3.up);   // side on to you
        }

        public void DebugLines(DebugLines lines) { }
    }
}

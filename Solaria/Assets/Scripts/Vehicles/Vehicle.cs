using UnityEngine;

namespace Solaria
{
    public enum VehicleKind { Car, Quad, Boat }

    /// <summary>Voiture, quad et bateau.</summary>
    public sealed class Vehicle : MonoBehaviour
    {
        public VehicleKind Kind { get; private set; }
        public bool Occupied;
        public Vector3 Seat { get; private set; }
        public float Width { get; private set; }
        public float Speed => body.isKinematic ? 0 : body.linearVelocity.magnitude;
        public string Label => Kind == VehicleKind.Car ? "la voiture" : Kind == VehicleKind.Quad ? "le quad" : "le bateau";

        Rigidbody body;
        Game game;
        readonly WheelCollider[] wheels = new WheelCollider[4];
        readonly Transform[] wheelViews = new Transform[4];
        float flipped, wake;

        public static Vehicle Spawn(Game game, VehicleKind kind, Vector3 position, float yaw)
        {
            var go = new GameObject(kind.ToString()) { layer = Layers.Vehicle };
            go.transform.SetParent(game.VehicleRoot, false);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0, yaw, 0));
            var v = go.AddComponent<Vehicle>();
            v.Init(game, kind);
            return v;
        }

        GameObject Visual(string name, MeshBuilder b, Vector3 local)
        {
            var go = new GameObject(name) { layer = Layers.Vehicle };
            go.transform.SetParent(transform, false);
            go.transform.localPosition = local;
            go.AddComponent<MeshFilter>().sharedMesh = b.Build(name);
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { game.SurfaceMaterial, game.FoliageMaterial };
            return go;
        }

        void Collider(Vector3 center, Vector3 size)
        {
            var c = gameObject.AddComponent<BoxCollider>();
            c.center = center;
            c.size = size;
        }

        void Init(Game g, VehicleKind kind)
        {
            game = g;
            Kind = kind;
            body = gameObject.AddComponent<Rigidbody>();
            body.interpolation = RigidbodyInterpolation.Interpolate;
            var b = new MeshBuilder();
            var dark = new Color(.08f, .08f, .09f);
            var chrome = new Color(.75f, .77f, .8f);
            void Box(Vector3 c, Vector3 s, Color color, float smooth = .75f, Vector3 euler = default) =>
                b.Box(c, s, Quaternion.Euler(euler), Tex.Flat, color, smooth);

            if (kind == VehicleKind.Car)
            {
                var paint = new Color(.85f, .17f, .1f);
                body.mass = 1200;
                Width = 1.85f;
                Seat = new Vector3(-.38f, 1.52f, -.1f);
                Box(new Vector3(0, .62f, 0), new Vector3(1.8f, .3f, 3.9f), paint, .8f);
                Box(new Vector3(0, .9f, 1.35f), new Vector3(1.7f, .28f, 1.25f), paint, .8f, new Vector3(5, 0, 0));
                Box(new Vector3(0, .9f, -1.55f), new Vector3(1.75f, .34f, .8f), paint, .8f);
                foreach (int s in new[] { -1, 1 })
                {
                    Box(new Vector3(s * .86f, .92f, -.25f), new Vector3(.1f, .36f, 2f), paint, .8f);
                    b.Tube(new Vector3(s * .84f, 1.05f, 1.05f), new Vector3(s * .8f, 2.02f, .7f), .035f, .035f, 8, Tex.Flat, dark, .5f);
                    b.Tube(new Vector3(s * .8f, 2.02f, .7f), new Vector3(s * .8f, 2.02f, -1f), .035f, .035f, 8, Tex.Flat, dark, .5f);
                    b.Tube(new Vector3(s * .8f, 2.02f, -1f), new Vector3(s * .82f, 1.05f, -1.35f), .04f, .04f, 8, Tex.Flat, dark, .5f);
                    Box(new Vector3(s * .6f, .72f, 1.97f), new Vector3(.3f, .17f, .04f), new Color(1f, .97f, .8f), .95f);
                    Box(new Vector3(s * .65f, .78f, -1.96f), new Vector3(.28f, .14f, .03f), new Color(.6f, .02f, .02f), .9f);
                    Box(new Vector3(s * .38f, .98f, -.55f), new Vector3(.55f, .55f, .12f), new Color(.25f, .17f, .1f), .2f, new Vector3(-8, 0, 0));
                }
                b.Tube(new Vector3(-.8f, 2.02f, -1f), new Vector3(.8f, 2.02f, -1f), .035f, .035f, 8, Tex.Flat, dark, .5f);
                b.Tube(new Vector3(-.8f, 2.02f, .7f), new Vector3(.8f, 2.02f, .7f), .035f, .035f, 8, Tex.Flat, dark, .5f);
                Box(new Vector3(0, 1.08f, .62f), new Vector3(1.6f, .2f, .28f), dark, .3f);
                b.Tube(new Vector3(-.38f, 1.04f, .55f), new Vector3(-.38f, 1.16f, .36f), .03f, .03f, 8, Tex.Flat, dark, .4f);
                for (int i = 0; i < 16; i++)
                {
                    Vector3 At(int k) => new Vector3(-.38f + Mathf.Cos(k * Mathf.PI / 8) * .17f, 1.17f + Mathf.Sin(k * Mathf.PI / 8) * .15f, .35f - Mathf.Sin(k * Mathf.PI / 8) * .08f);
                    b.Tube(At(i), At(i + 1), .022f, .022f, 6, Tex.Flat, dark, .35f);
                }
                Box(new Vector3(0, .55f, 2f), new Vector3(1.75f, .2f, .14f), chrome, .85f);
                Box(new Vector3(0, .55f, -2f), new Vector3(1.75f, .2f, .14f), chrome, .85f);
                Collider(new Vector3(0, .82f, 0), new Vector3(1.8f, .62f, 3.95f));
                Collider(new Vector3(0, 1.55f, -.35f), new Vector3(1.65f, .65f, 1.5f));
                Wheels(.86f, 1.35f, .42f, .3f, .28f);
                body.centerOfMass = new Vector3(0, .35f, 0);
            }
            else if (kind == VehicleKind.Quad)
            {
                var paint = new Color(.12f, .45f, .85f);
                body.mass = 340;
                Width = 1.25f;
                Seat = new Vector3(0, 1.62f, -.15f);
                Box(new Vector3(0, .62f, 0), new Vector3(.55f, .34f, 1.5f), dark, .4f);
                Box(new Vector3(0, .86f, .48f), new Vector3(.66f, .2f, .62f), paint, .85f, new Vector3(-10, 0, 0));
                Box(new Vector3(0, .92f, -.3f), new Vector3(.34f, .16f, .85f), dark, .25f);
                foreach (int s in new[] { -1, 1 })
                {
                    Box(new Vector3(s * .48f, .82f, .68f), new Vector3(.4f, .07f, .62f), paint, .85f);
                    Box(new Vector3(s * .48f, .82f, -.68f), new Vector3(.4f, .07f, .62f), paint, .85f);
                    b.Tube(new Vector3(0, 1.12f, .42f), new Vector3(s * .42f, 1.16f, .34f), .025f, .025f, 8, Tex.Flat, chrome, .85f);
                    b.Tube(new Vector3(s * .42f, 1.16f, .34f), new Vector3(s * .55f, 1.16f, .32f), .035f, .035f, 8, Tex.Flat, dark, .2f, true);
                }
                b.Tube(new Vector3(0, .8f, .52f), new Vector3(0, 1.12f, .42f), .035f, .035f, 8, Tex.Flat, chrome, .85f);
                Box(new Vector3(0, .9f, .8f), new Vector3(.3f, .14f, .1f), new Color(1f, .97f, .8f), .95f);
                Collider(new Vector3(0, .72f, 0), new Vector3(.9f, .5f, 1.6f));
                Wheels(.52f, .68f, .34f, .26f, .22f);
                body.centerOfMass = new Vector3(0, .25f, 0);
            }
            else
            {
                var white = new Color(.95f, .95f, .92f);
                var wood = new Color(.85f, .62f, .4f);
                body.mass = 600;
                Width = 2.1f;
                Seat = new Vector3(0, 1.45f, -1f);
                b.Box(new Vector3(0, .12f, -.2f), new Vector3(1.8f, .16f, 3.6f), Quaternion.identity, Tex.Planks, wood, .2f);
                foreach (int s in new[] { -1, 1 })
                {
                    Box(new Vector3(s * .96f, .42f, -.3f), new Vector3(.12f, .66f, 3.5f), white, .8f, new Vector3(0, 0, -s * 10));
                    Box(new Vector3(s * .52f, .42f, 2.02f), new Vector3(.12f, .66f, 1.5f), white, .8f, new Vector3(0, -s * 36, -s * 6));
                    Box(new Vector3(s * 1f, .75f, -.3f), new Vector3(.14f, .07f, 3.55f), new Color(.1f, .35f, .7f), .8f);
                }
                Box(new Vector3(0, .42f, -2.02f), new Vector3(1.95f, .66f, .12f), white, .8f);
                Box(new Vector3(0, .15f, 2.1f), new Vector3(.8f, .12f, 1.2f), white, .8f);
                b.Box(new Vector3(0, .62f, -1.15f), new Vector3(1.75f, .08f, .4f), Quaternion.identity, Tex.Planks, wood, .2f);
                b.Box(new Vector3(0, .62f, .5f), new Vector3(1.75f, .08f, .4f), Quaternion.identity, Tex.Planks, wood, .2f);
                Box(new Vector3(0, .62f, -2.3f), new Vector3(.34f, .42f, .4f), dark, .7f);
                b.Tube(new Vector3(0, .45f, -2.3f), new Vector3(0, -.25f, -2.34f), .06f, .06f, 8, Tex.Flat, dark, .6f);
                Collider(new Vector3(0, .3f, -.2f), new Vector3(1.95f, .55f, 3.7f));
                Collider(new Vector3(0, .3f, 2f), new Vector3(1f, .5f, 1f));
                body.centerOfMass = new Vector3(0, .05f, -.2f);
                body.linearDamping = .25f;
                body.angularDamping = 1.6f;
            }
            Visual("carrosserie", b, Vector3.zero);
        }

        void Wheels(float x, float z, float radius, float height, float width)
        {
            var b = new MeshBuilder();
            b.Tube(new Vector3(-width / 2, 0, 0), new Vector3(width / 2, 0, 0), radius, radius, 18, Tex.Flat, new Color(.06f, .06f, .065f), .15f, true);
            b.Tube(new Vector3(-width / 2 - .01f, 0, 0), new Vector3(width / 2 + .01f, 0, 0), radius * .55f, radius * .55f, 12, Tex.Flat, new Color(.75f, .77f, .8f), .85f, true);
            for (int k = 0; k < 4; k++)
                b.Box(Vector3.zero, new Vector3(width + .04f, radius * 1.05f, radius * .14f), Quaternion.Euler(k * 45, 0, 0), Tex.Flat, new Color(.25f, .26f, .28f), .7f);
            var mesh = b.Build("roue");
            for (int i = 0; i < 4; i++)
            {
                var local = new Vector3(i % 2 == 0 ? -x : x, height + .18f, i < 2 ? z : -z);
                var go = new GameObject("appui " + i);
                go.transform.SetParent(transform, false);
                go.transform.localPosition = local;
                var w = go.AddComponent<WheelCollider>();
                w.radius = radius;
                w.mass = body.mass * .025f;
                w.suspensionDistance = .28f;
                w.suspensionSpring = new JointSpring { spring = body.mass * 28f, damper = body.mass * 3.2f, targetPosition = .5f };
                var f = w.forwardFriction;
                f.stiffness = 1.6f;
                w.forwardFriction = f;
                var s = w.sidewaysFriction;
                s.stiffness = 1.8f;
                w.sidewaysFriction = s;
                wheels[i] = w;
                var view = new GameObject("roue " + i) { layer = Layers.Vehicle };
                view.transform.SetParent(transform, false);
                view.transform.localPosition = new Vector3(local.x, height, local.z);
                view.AddComponent<MeshFilter>().sharedMesh = mesh;
                view.AddComponent<MeshRenderer>().sharedMaterials = new[] { game.SurfaceMaterial, game.FoliageMaterial };
                wheelViews[i] = view.transform;
            }
        }

        void FixedUpdate()
        {
            // loin du joueur, le sol physique n'existe plus : on fige
            bool far = !Occupied && (transform.position - game.Player.transform.position).sqrMagnitude > 70f * 70f;
            bool ready = game.Terrain.IsReady(transform.position);
            if (body.isKinematic != (far || !ready)) body.isKinematic = far || !ready;
            if (body.isKinematic) return;

            float throttle = Occupied ? InputHub.Move.y : 0, steer = Occupied ? InputHub.Move.x : 0;
            bool brake = Occupied && InputHub.Jump;
            if (Kind == VehicleKind.Boat) Float(throttle, steer);
            else Roll(throttle, steer, brake);

            if (transform.position.y < -520f) Recover();
        }

        void Roll(float throttle, float steer, bool brake)
        {
            float speed = Vector3.Dot(body.linearVelocity, transform.forward);
            float top = Kind == VehicleKind.Car ? 28f : 22f;
            float torque = body.mass * (Kind == VehicleKind.Car ? .55f : .5f);
            bool reverse = throttle * speed < -.5f;
            // dans l'eau on s'enlise : impossible de rouler au fond d'un lac, mais on peut faire demi-tour
            bool wading = game.Water.Submerged(transform.position + Vector3.up * .55f, out _);
            body.linearDamping = wading ? 2.2f : 0f;
            if (wading) top = 4f;
            float angle = Mathf.Lerp(34f, 12f, Mathf.Abs(speed) / top);
            for (int i = 0; i < 4; i++)
            {
                var w = wheels[i];
                w.motorTorque = !reverse && Mathf.Abs(speed) < (throttle < 0 ? 8f : top) ? throttle * torque * .5f : 0;
                w.brakeTorque = brake || reverse ? torque * 2.5f : !Occupied || Mathf.Abs(throttle) < .05f ? torque * (Occupied ? .15f : 3f) : 0;
                if (i < 2) w.steerAngle = steer * angle;
                w.GetWorldPose(out var pos, out var rot);
                wheelViews[i].SetPositionAndRotation(pos, rot);
            }
            // barre antiroulis
            for (int axle = 0; axle < 4; axle += 2)
            {
                var l = wheels[axle];
                var r = wheels[axle + 1];
                bool gl = l.GetGroundHit(out var hl), gr = r.GetGroundHit(out var hr);
                float tl = gl ? (-l.transform.InverseTransformPoint(hl.point).y - l.radius) / l.suspensionDistance : 1f;
                float tr = gr ? (-r.transform.InverseTransformPoint(hr.point).y - r.radius) / r.suspensionDistance : 1f;
                float force = (tl - tr) * body.mass * 6f;
                if (gl) body.AddForceAtPosition(l.transform.up * -force, l.transform.position);
                if (gr) body.AddForceAtPosition(r.transform.up * force, r.transform.position);
            }
            // dans l'eau, on rame
            if (game.Water.Submerged(transform.position + Vector3.up * .6f, out _))
            {
                body.AddForce(-body.linearVelocity * body.mass * 2.5f);
                body.AddForce(Vector3.up * body.mass * 6f);
            }
        }

        void Float(float throttle, float steer)
        {
            int wet = 0;
            foreach (var local in new[] { new Vector3(-.8f, .2f, 1.4f), new Vector3(.8f, .2f, 1.4f), new Vector3(-.8f, .2f, -1.7f), new Vector3(.8f, .2f, -1.7f) })
            {
                var p = transform.TransformPoint(local);
                if (!game.Water.Submerged(p, out float level)) continue;
                wet++;
                float depth = Mathf.Clamp(level - p.y, 0, .7f);
                var v = body.GetPointVelocity(p);
                body.AddForceAtPosition(Vector3.up * (depth * body.mass * 12f - v.y * body.mass * .7f), p);
            }
            if (wet == 0) return;
            var forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            var velocity = body.linearVelocity;
            if (game.Water.Submerged(transform.TransformPoint(new Vector3(0, .1f, -2.2f)), out _))
            {
                body.AddForce(forward * throttle * body.mass * (throttle > 0 ? 6.5f : 2.5f));
                float speed = Vector3.Dot(velocity, forward);
                body.AddTorque(Vector3.up * steer * body.mass * (1.2f + Mathf.Min(Mathf.Abs(speed), 8f) * .25f) * (speed < -.5f ? -1 : 1));
            }
            // la coque résiste au dérapage
            var lateral = transform.right * Vector3.Dot(velocity, transform.right);
            body.AddForce(-lateral * body.mass * 1.8f);
            body.AddForce(-forward * Vector3.Dot(velocity, forward) * body.mass * .18f);
            var upright = Vector3.Cross(transform.up, Vector3.up);
            body.AddTorque(upright * body.mass * 3f);
        }

        public void Recover()
        {
            var p = transform.position;
            float ground = World.Height(p.x, p.z);
            if (World.NaturalWater(p.x, p.z, out float level)) ground = Mathf.Max(ground, level);
            transform.SetPositionAndRotation(new Vector3(p.x, Mathf.Max(p.y, ground) + 1.2f, p.z), Quaternion.Euler(0, transform.eulerAngles.y, 0));
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        void Update()
        {
            if (!body.isKinematic && transform.up.y < .25f && Speed < 2f) flipped += Time.deltaTime;
            else flipped = 0;
            if (flipped > 2f) { flipped = 0; Recover(); }
            if (!Occupied) return;
            float rev = Mathf.Abs(InputHub.Move.y);
            Sfx.Engine(.35f + rev * .65f, (Kind == VehicleKind.Quad ? 1.35f : Kind == VehicleKind.Boat ? .8f : 1f) * (.7f + Speed / 22f + rev * .25f));
            if (Kind == VehicleKind.Boat && Speed > 3f && (wake -= Time.deltaTime) < 0)
            {
                wake = .12f;
                game.Effects.Dust(transform.position - transform.forward * 2.4f + Vector3.up * .15f, new Color(.92f, .97f, 1f), 5, .5f);
            }
        }
    }
}

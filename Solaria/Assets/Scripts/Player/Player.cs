using UnityEngine;

namespace Solaria
{
    /// <summary>Le personnage en vue à la première personne : marche, course, saut, nage, conduite.</summary>
    public sealed class Player : MonoBehaviour
    {
        const float Height = 1.8f, Eye = 1.66f;

        public Camera Cam { get; private set; }
        public float Yaw, Pitch;
        public Vehicle Vehicle { get; private set; }
        public bool Swimming { get; private set; }
        public bool HeadUnderwater { get; private set; }

        Game game;
        CharacterController body;
        float fall, bob, stepAt, seatYaw;
        Vector3 momentum;

        public void Init(Game g, Camera cam)
        {
            game = g;
            Cam = cam;
            gameObject.layer = Layers.Player;
            body = gameObject.AddComponent<CharacterController>();
            body.height = Height;
            body.radius = .34f;
            body.center = new Vector3(0, Height / 2, 0);
            body.stepOffset = .55f;
            body.slopeLimit = 55f;
            body.skinWidth = .04f;
            cam.transform.SetParent(transform, false);
            cam.transform.localPosition = new Vector3(0, Eye, 0);
        }

        public void Teleport(Vector3 p)
        {
            body.enabled = false;
            transform.position = p;
            body.enabled = true;
            fall = 0;
            momentum = Vector3.zero;
        }

        public void Enter(Vehicle v)
        {
            Vehicle = v;
            v.Occupied = true;
            body.enabled = false;
            seatYaw = 0;
            Pitch = 8f;
        }

        public void Exit()
        {
            if (Vehicle == null) return;
            var v = Vehicle;
            Vehicle = null;
            v.Occupied = false;
            var t = v.transform;
            var side = Vector3.ProjectOnPlane(t.right, Vector3.up).normalized;
            var exit = t.position - side * (v.Width / 2 + .7f) + Vector3.up * .4f;
            if (Physics.CheckCapsule(exit + Vector3.up * .5f, exit + Vector3.up * 1.4f, .33f, Layers.Hittable))
                exit = t.position + Vector3.up * 2.2f;
            Yaw = t.eulerAngles.y;
            body.enabled = true;
            Teleport(exit);
            transform.rotation = Quaternion.Euler(0, Yaw, 0);
            Cam.transform.SetParent(transform, false);
        }

        public void Tick()
        {
            float dt = Mathf.Min(Time.deltaTime, .05f);
            if (Vehicle != null) { Drive(dt); return; }

            Yaw += InputHub.Look.x;
            Pitch = Mathf.Clamp(Pitch - InputHub.Look.y, -88f, 88f);
            transform.rotation = Quaternion.Euler(0, Yaw, 0);

            var p = transform.position;
            // le sol proche n'est pas encore construit : on attend sans tomber
            if (!game.Terrain.IsReady(p)) return;

            bool deep = game.Water.Submerged(p + Vector3.up * 1.05f, out float level);
            HeadUnderwater = game.Water.Submerged(p + Vector3.up * Eye, out _);
            if (deep && !Swimming && fall < -4f) { Sfx.Play(Sfx.Sound.Splash); fall *= .25f; }
            Swimming = deep;

            var input = InputHub.Move;
            Vector3 velocity;
            if (Swimming)
            {
                var look = Cam.transform.rotation * new Vector3(input.x, 0, input.y) * 3.2f;
                float up = InputHub.Jump ? 2.6f : 0f;
                // on flotte : la tête revient à la surface
                float buoyancy = Mathf.Clamp((level - (p.y + 1.45f)) * 2.2f, -.6f, 1.6f);
                if (input.y > .1f && Pitch > 25f) buoyancy = 0;
                momentum = Vector3.Lerp(momentum, look + Vector3.up * (up + buoyancy), dt * 5f);
                if (InputHub.JumpPressed && level - p.y < 1.6f) momentum.y = 4.6f;       // se hisser sur la berge
                velocity = momentum;
                fall = velocity.y;
            }
            else
            {
                float speed = InputHub.Run ? 8f : 4.6f;
                var wish = transform.rotation * new Vector3(input.x, 0, input.y) * speed;
                if (game.Water.Submerged(p + Vector3.up * .5f, out _)) wish *= .62f;
                momentum = Vector3.Lerp(momentum, wish, dt * (body.isGrounded ? 12f : 2.5f));
                momentum.y = 0;
                if (body.isGrounded)
                {
                    if (fall < -13f) game.Damage((-13f - fall) * 7f, "Chute");
                    fall = -3f;
                    if (InputHub.Jump) fall = 6.2f;
                }
                fall = Mathf.Max(fall - 17f * dt, -45f);
                velocity = momentum + Vector3.up * fall;
            }
            body.Move(velocity * dt);

            // hors de l'île : on reste dans la zone jouable
            p = transform.position;
            var clamped = new Vector3(Mathf.Clamp(p.x, -150f, World.Size + 150f), p.y, Mathf.Clamp(p.z, -150f, World.Size + 150f));
            if (clamped != p) Teleport(clamped);
            // filet de sécurité : jamais à l'intérieur de la matière
            if (game.Terrain.Edits.Solid(p + Vector3.up * .9f) && game.Terrain.Edits.Solid(p + Vector3.up * Eye))
                Teleport(p + Vector3.up * 1.2f);

            float planar = new Vector2(body.velocity.x, body.velocity.z).magnitude;
            if (body.isGrounded && planar > 1f && !Swimming)
            {
                bob += dt * planar * 1.55f;
                if (bob > stepAt) { stepAt = bob + Mathf.PI; Sfx.Play(Sfx.Sound.Step, .5f); }
            }
            Cam.transform.localPosition = new Vector3(Mathf.Cos(bob) * .025f, Eye + Mathf.Abs(Mathf.Sin(bob)) * .04f, 0);
            Cam.transform.localRotation = Quaternion.Euler(Pitch, 0, 0);
        }

        void Drive(float dt)
        {
            seatYaw = Mathf.Clamp(seatYaw + InputHub.Look.x, -150f, 150f);
            Pitch = Mathf.Clamp(Pitch - InputHub.Look.y, -60f, 70f);
            // le regard revient vers l'avant quand on roule
            if (InputHub.Look.sqrMagnitude < .001f && Vehicle.Speed > 4f) seatYaw = Mathf.MoveTowards(seatYaw, 0, dt * 35f);
            var t = Vehicle.transform;
            transform.position = t.position;
            var flat = Quaternion.Euler(0, t.eulerAngles.y, 0);
            // on suit la pente du véhicule à moitié, pour limiter le mal des transports
            var basis = Quaternion.Slerp(flat, t.rotation, .6f);
            Cam.transform.SetParent(null, true);
            Cam.transform.position = t.TransformPoint(Vehicle.Seat);
            Cam.transform.rotation = basis * Quaternion.Euler(Pitch, seatYaw, 0);
            Swimming = false;
            HeadUnderwater = false;
        }
    }
}

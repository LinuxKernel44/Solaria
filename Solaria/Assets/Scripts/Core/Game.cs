using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Solaria
{
    /// <summary>Conductor: builds the world, runs the game loop, saves.</summary>
    public sealed class Game : MonoBehaviour
    {
        public TerrainSystem Terrain { get; private set; }
        public WaterSystem Water { get; private set; }
        public VegetationSystem Vegetation { get; private set; }
        public Structures Structures { get; private set; }
        public SkyWeather Sky { get; private set; }
        public Effects Effects { get; private set; }
        public Player Player { get; private set; }
        public Tools Tools { get; private set; }
        public Transform VehicleRoot { get; private set; }
        public Material SurfaceMaterial { get; private set; }
        public Material FoliageMaterial { get; private set; }

        public Inventory Inventory = new Inventory();
        public bool Creative { get; private set; }
        public float Health { get; private set; } = 100;
        public float Hunger { get; private set; } = 100;

        Hud hud;
        Camera cam;
        Wildlife wildlife;
        readonly List<Vehicle> vehicles = new List<Vehicle>();
        readonly Dictionary<long, int> plantHits = new Dictionary<long, int>();
        readonly Dictionary<long, float> picked = new Dictionary<long, float>();
        readonly List<(Plant plant, Matrix4x4 matrix)> fallen = new List<(Plant, Matrix4x4)>();
        readonly List<(float time, Vector3 center, float radius)> refills = new List<(float, Vector3, float)>();
        bool playing;
        float autosave = 45f, drowning, seaCheck, sea;
        System.Action interact;
        Light headlamp;

        void Start()
        {
            // English number formats whatever the phone language
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            Settings.Load();
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Settings.ApplyFrameRate();
            cam = new GameObject("camera").AddComponent<Camera>();
            cam.gameObject.tag = "MainCamera";
            cam.gameObject.AddComponent<AudioListener>();
            cam.nearClipPlane = .12f;
            cam.farClipPlane = 9000f;
            cam.fieldOfView = 68f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(.05f, .2f, .3f);
            gameObject.AddComponent<Sfx>();
            hud = Hud.Create(this);
            var test = TestCommand();
            if (test != null && test.Contains("mute")) AudioListener.volume = 0;
            if (test != null) StartCoroutine(Begin(test.Contains("creative"), true));
            else
            {
                hud.ShowTitle(SaveData.Exists, (creative, fresh) => StartCoroutine(Begin(creative, fresh)));
                // once per launch, not after every return to the title screen
                if (Settings.AutoUpdate && Updater.Instance.Now == Updater.State.Idle) Updater.Instance.Check();
            }
        }

        static Material Load(string name)
        {
            var m = Resources.Load<Material>("Materials/" + name);
            if (m == null) throw new System.InvalidOperationException("Missing material: " + name);
            return m;
        }

        T Add<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            return go.AddComponent<T>();
        }

        IEnumerator Begin(bool creative, bool fresh)
        {
            var loaded = hud.ShowLoading();
            yield return null;
            if (fresh) SaveData.Delete();
            var save = fresh ? null : SaveData.Load();
            Creative = save?.creative ?? creative;

            World.Load();
            SurfaceMaterial = Load("Surface");
            FoliageMaterial = Load("Foliage");

            Effects = Add<Effects>("effects");
            Effects.particle = Load("Particle");
            Effects.surface = SurfaceMaterial;
            Effects.foliage = FoliageMaterial;
            Effects.Init();

            Sky = Add<SkyWeather>("sky");
            Sky.particle = Load("Particle");
            Sky.sky = Load("Sky");
            Sky.Init();
            cam.clearFlags = CameraClearFlags.Skybox;

            headlamp = new GameObject("headlamp").AddComponent<Light>();
            headlamp.transform.SetParent(cam.transform, false);
            headlamp.transform.localPosition = new Vector3(0, .3f, -.8f);
            headlamp.type = LightType.Point;
            headlamp.color = new Color(1f, .93f, .8f);
            headlamp.range = 18f;
            headlamp.shadows = LightShadows.None;
            headlamp.enabled = false;

            Terrain = Add<TerrainSystem>("ground");
            Terrain.material = Load("Terrain");
            if (save != null)
            {
                try { Terrain.Edits.Load(SaveData.EditsPath); }
                catch (System.Exception e) { Debug.LogException(e); }
                Inventory = save.inventory;
                Health = save.health;
                Hunger = save.hunger;
                Sky.Hour = save.hour;
            }
            yield return null;

            Water = Add<WaterSystem>("water");
            Water.material = Load("Water");
            Water.terrain = Terrain;
            Water.BuildNatural();
            Water.BuildWaterfall(World.Info.waterfall, Load("Waterfall"));
            yield return null;

            Vegetation = Add<VegetationSystem>("vegetation");
            Vegetation.solid = SurfaceMaterial;
            Vegetation.foliage = FoliageMaterial;
            Vegetation.terrain = Terrain;
            Vegetation.Init();
            if (save != null) foreach (long k in save.removedPlants) Vegetation.Forget(k);

            Structures = Add<Structures>("structures");
            Structures.surface = SurfaceMaterial;
            Structures.foliage = FoliageMaterial;
            Structures.terrain = Terrain;
            Structures.effects = Effects;
            Structures.vegetation = Vegetation;
            if (save != null)
            {
                Structures.destroyed.UnionWith(save.destroyed);
                Structures.opened.UnionWith(save.openedChests);
            }
            Structures.Build();
            Structures.Revealed += chest => Say("Something is glittering in the dirt!");
            yield return null;

            var spawn = save?.position ?? Spawn();
            Player = Add<Player>("player");
            Player.Init(this, cam);
            Player.Yaw = save?.yaw ?? 40f;
            Player.Teleport(spawn);
            VehicleRoot = Add<Transform>("vehicles");

            ApplySettings();
            Terrain.SetFocus(spawn);
            do { Terrain.Step(200f); yield return null; } while (Terrain.Busy);
            Terrain.Step(50f);
            Vegetation.Stream(spawn + Vector3.up * 1.6f, 4000f);
            Water.Restore(SaveData.FloodPath);
            Terrain.Changed += OnGroundChanged;

            Tools = Add<Tools>("tools");
            Tools.Init(this);
            wildlife = Add<Wildlife>("wildlife");
            wildlife.Init(this);
            Physics.SyncTransforms();
            SpawnInitialVehicles(save);
            hud.BuildControls();
            loaded();
            playing = true;
            Say(save == null
                ? "Welcome to Solaria! The shovel is in your hand: aim at the ground and dig."
                : "Game resumed.", 6f);
        }

        static Vector3 Spawn() => World.OnGround(World.Info.spawn[0], World.Info.spawn[1], .3f);

        // ------------------------------------------------------------------ settings
        public void ApplySettings()
        {
            Settings.ApplyFrameRate();
            if (Terrain == null) return;
            ShaderPack.Apply(cam, Settings.Shaders);
            var p = Settings.Preset;
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null)
            {
                urp.renderScale = p == Preset.Low ? .65f : p == Preset.Smooth ? .75f : p == Preset.Quality ? .85f : 1f;
                urp.shadowDistance = p == Preset.Low ? 45f : p == Preset.Smooth ? 60f : p == Preset.Quality ? 100f : 150f;
                urp.shadowCascadeCount = p == Preset.Max ? 4 : 2;
                // with shaders, FXAA replaces multisampling (except on Maximum)
                urp.msaaSampleCount = p == Preset.Max ? 4 : p == Preset.Low || Settings.Shaders ? 1 : 2;
            }
            Terrain.voxelRadius = p == Preset.Low ? 32f : p == Preset.Max ? 64f : 48f;
            Terrain.lodFactor = p == Preset.Low ? 1.05f : p == Preset.Smooth ? 1.2f : p == Preset.Max ? 1.8f : 1.45f;
            Terrain.tileQuads = p == Preset.Low ? 16 : p == Preset.Smooth ? 24 : 32;
            Vegetation.treeDistance = p == Preset.Low ? 260f : p == Preset.Smooth ? 420f : p == Preset.Quality ? 620f : 850f;
            Vegetation.detailDistance = p == Preset.Low ? 22f : p == Preset.Smooth ? 30f : p == Preset.Quality ? 45f : 60f;
            Vegetation.lod0 = p == Preset.Low ? 22f : p == Preset.Smooth ? 32f : p == Preset.Quality ? 48f : 70f;
            Vegetation.lod1 = p == Preset.Low ? 70f : p == Preset.Smooth ? 110f : p == Preset.Quality ? 170f : 240f;
            float density = p == Preset.Low ? .5f : p == Preset.Smooth ? .75f : p == Preset.Quality ? 1f : 1.6f;
            if (!Mathf.Approximately(density, Vegetation.density)) { Vegetation.density = density; Vegetation.Reload(); }
            if (playing) Terrain.Rebuild();
        }

        // ------------------------------------------------------------------ loop
        void Update()
        {
            if (!playing) return;
            InputHub.Poll();
            if (InputHub.MenuPressed) { if (hud.MenuOpen) hud.CloseMenu(); else hud.OpenPause(); }
            if (InputHub.MapPressed) { if (hud.MenuOpen) hud.CloseMenu(); else hud.OpenMap(); }
            RunTest();
            bool paused = hud.MenuOpen;
            if (!paused)
            {
                Player.Tick();
                Tools.Tick(Player.Vehicle == null);
                Interactions();
                Survive(Time.deltaTime);
            }
            else InputHub.Release();

            var eye = cam.transform.position;
            Terrain.SetFocus(Player.transform.position);
            Vegetation.Stream(eye, 3f);
            Vegetation.UpdateColliders(Player.transform.position, Time.deltaTime);
            Structures.Tick(Player.transform.position, Sky.Wind);
            wildlife.Tick(Player.transform.position);
            if ((seaCheck -= Time.deltaTime) < 0) { seaCheck = 1f; sea = SeaNearby(eye); }
            bool sheltered = eye.y < World.Height(eye.x, eye.z) - 2.5f;
            float underground = World.Height(eye.x, eye.z) - eye.y;
            headlamp.enabled = underground > 2.5f;
            headlamp.intensity = Mathf.Clamp01((underground - 2.5f) / 8f) * 10f;
            Shader.SetGlobalVector("_SolarPlayer", Player.Vehicle == null ? Player.transform.position : new Vector3(0, -999, 0));
            Sky.Tick(cam, sheltered, sheltered ? 0 : Mathf.Max(sea, Waterfall(eye) * 1.4f), Water.Submerged(eye, out _));   // sea, lake, river or flooded hole
            if (Player.Vehicle == null) Sfx.Engine(0, .7f);
            hud.Tick(PromptText);
            if (!paused) RefillMaze();
            if ((autosave -= Time.deltaTime) < 0) Save();
        }

        void LateUpdate()
        {
            if (playing) Vegetation.Draw(cam);
        }

        float mistIn;

        // mist and rumble at the foot of the waterfall; returns proximity (0 to 1)
        float Waterfall(Vector3 eye)
        {
            var w = World.Info.waterfall;
            var foot = new Vector3(w.x + w.dx, w.bottom + .5f, w.z);
            float distance = Vector3.Distance(eye, foot);
            if (distance < 220f && (mistIn -= Time.deltaTime) < 0)
            {
                mistIn = .12f;
                Effects.Dust(foot + new Vector3(Random.Range(-.4f, .4f) * w.width, 0, Random.Range(-1f, 1f)), new Color(.95f, .98f, 1f), 3, 2.5f);
            }
            return Mathf.Clamp01(1f - distance / 90f);
        }

        static float SeaNearby(Vector3 eye)
        {
            float best = 0;
            foreach (var d in new[] { 0f, 25f, 60f })
                for (int i = 0; i < 8; i++)
                {
                    float x = eye.x + Mathf.Cos(i * .785f) * d, z = eye.z + Mathf.Sin(i * .785f) * d;
                    if (World.NaturalWater(x, z, out float level) && level < .1f && World.Height(x, z) < 0)
                        best = Mathf.Max(best, 1f - d / 80f);
                }
            return best * Mathf.Clamp01(1f - (eye.y - 4f) / 60f);
        }

        // ------------------------------------------------------------------ interactions
        string PromptText;

        void Interactions()
        {
            PromptText = null;
            interact = null;
            if (Player.Vehicle != null)
            {
                PromptText = "EXIT";
                interact = Player.Exit;
            }
            else
            {
                var t = cam.transform;
                if (Physics.Raycast(t.position, t.forward, out var hit, 3.8f, Layers.Hittable))
                {
                    if (hit.collider.TryGetComponent(out Chest chest)) { PromptText = "OPEN"; interact = () => OpenChest(chest); }
                    else if (hit.collider.TryGetComponent(out Door door)) { PromptText = "DOOR"; interact = door.Toggle; }
                    else if (hit.collider.TryGetComponent(out PlantRef plant) && plant.plant == Plant.Apple) { PromptText = "PICK"; interact = () => Pick(plant); }
                }
                if (interact == null)
                    foreach (var v in vehicles)
                        if ((v.transform.position - Player.transform.position).sqrMagnitude < 14f)
                        {
                            var vehicle = v;
                            PromptText = v.Kind == VehicleKind.Boat ? "SAIL" : "DRIVE";
                            interact = () => Player.Enter(vehicle);
                            break;
                        }
            }
            if (InputHub.InteractPressed) interact?.Invoke();
        }

        void OpenChest(Chest chest)
        {
            Structures.Open(chest);
            Gain(crystal: chest.crystals, stone: chest.stone, fruit: 2);
            Say($"{chest.label}: {chest.crystals} crystals, {chest.stone} stone, 2 fruit", 4.5f);
            Effects.Dust(chest.transform.position + Vector3.up * .5f, new Color(1f, .86f, .35f), 40, .6f);
            Sfx.Play(Sfx.Sound.Pop, 1f, 1.4f);
            Save();
        }

        static long Key(PlantRef p) => ((long)p.cell.x << 32) | ((long)p.cell.y << 16) | (uint)p.index;

        public bool DamagePlant(PlantRef plant, int damage)
        {
            long key = Key(plant);
            plantHits.TryGetValue(key, out int hits);
            hits += damage;
            int needed = plant.plant == Plant.Bush ? 1 : plant.plant == Plant.Rock ? 7 : plant.plant == Plant.Cactus ? 3 : 8;
            if (hits < needed) { plantHits[key] = hits; return false; }
            plantHits.Remove(key);
            return true;
        }

        void Pick(PlantRef tree)
        {
            long key = Key(tree);
            if (picked.TryGetValue(key, out float at) && Time.time - at < 240f) { Say("This tree has no fruit left for now."); return; }
            picked[key] = Time.time;
            Gain(fruit: 3);
            Say("Picked 3 fruit");
            Sfx.Play(Sfx.Sound.Leaves);
        }

        public void Eat()
        {
            if (Inventory.fruit <= 0 || Creative) return;
            Inventory.fruit--;
            Hunger = Mathf.Min(100, Hunger + 22);
            Health = Mathf.Min(100, Health + 8);
            Sfx.Play(Sfx.Sound.Pop, .8f, .8f);
        }

        // ------------------------------------------------------------------ resources and health
        public void Say(string message, float seconds = 3.5f) => hud.Say(message, seconds);

        public void Gain(int wood = 0, int stone = 0, int crystal = 0, int fruit = 0)
        {
            Inventory.wood += wood;
            Inventory.stone += stone;
            Inventory.crystal += crystal;
            Inventory.fruit += fruit;
        }

        float stoneRest, crystalRest;

        public void Excavated(DigResult result, float depth)
        {
            if (Creative) return;
            Inventory.dirt = Mathf.Min(999, Inventory.dirt + result.removed);
            // below the loose soil, the ground yields stone, then crystals
            if (depth > 6f) stoneRest += result.removed * .8f;
            if (depth > 40f) crystalRest += result.removed * .03f * Mathf.Clamp(depth / 80f, .5f, 4f);
            int s = (int)stoneRest, c = (int)crystalRest;
            stoneRest -= s;
            crystalRest -= c;
            Gain(stone: s, crystal: c);
        }

        public void Damage(float amount, string cause)
        {
            if (Creative || amount <= 0) return;
            Health -= amount;
            Say($"{cause}: -{amount:0} health", 2f);
            if (Health > 0) return;
            Health = 100;
            Hunger = 80;
            ReturnToVillage();
            Say("You passed out. You wake up in the village with your whole backpack.", 6f);
        }

        void Survive(float dt)
        {
            if (Creative) { Health = Hunger = 100; return; }
            Hunger = Mathf.Max(0, Hunger - dt * (InputHub.Run ? .11f : .06f));
            if (Hunger <= 0) Damage(0, "");
            if (Hunger <= 0) Health = Mathf.Max(15, Health - dt * .5f);       // hunger weakens without killing
            else if (Hunger > 50) Health = Mathf.Min(100, Health + dt * .7f);
            drowning = Player.HeadUnderwater ? drowning + dt : 0;
            if (drowning > 18f) { drowning = 16f; Damage(12, "Out of air"); }
        }

        // ------------------------------------------------------------------ the ground changes
        void OnGroundChanged(Vector3 center, float radius, bool added)
        {
            Water.OnGroundChanged(center, radius, added);
            if (added) return;
            fallen.Clear();
            Vegetation.OnGroundChanged(center, radius, fallen);
            foreach (var (plant, matrix) in fallen)
                Effects.Fell(Vegetation.MeshOf(plant), matrix, (Vector3)matrix.GetColumn(3) - Player.transform.position);
            Structures.OnGroundChanged(center, radius);
            // the labyrinth cannot be bypassed from below: its floor closes back up
            if (World.InMaze(center.x, center.z)) refills.Add((Time.time + 9f, center, radius));
        }

        void RefillMaze()
        {
            if (refills.Count == 0 || Time.time < refills[0].time) return;
            var (_, center, radius) = refills[0];
            var feet = Player.transform.position;
            var closest = new Vector3(feet.x, Mathf.Clamp(center.y, feet.y, feet.y + 1.8f), feet.z);
            refills.RemoveAt(0);
            if ((closest - center).magnitude < radius + 1.2f) { refills.Add((Time.time + 4f, center, radius)); return; }
            Terrain.Brush(center, radius + .7f, true);
        }

        public void Crater()
        {
            var t = cam.transform;
            if (!Physics.Raycast(t.position, t.forward, out var hit, 120f, 1 << Layers.Terrain) || hit.distance < 9f)
            {
                Say("Aim at the ground a little farther away.");
                return;
            }
            float depth = World.Height(hit.point.x, hit.point.z) - hit.point.y;
            var color = Tools.SoilColor(depth, World.DominantLayer(hit.point.x, hit.point.z));
            Terrain.Brush(hit.point, 5.5f, false);
            Effects.Dust(hit.point, color, 90, 5f);
            Effects.Debris(hit.point + Vector3.up * 2f, Vector3.one * 3f, color, 24, .5f);
            Sfx.Play(Sfx.Sound.Thunder, 1f, 1.5f);
        }

        // ------------------------------------------------------------------ travel and vehicles
        public void TeleportTo(float x, float z)
        {
            if (Player.Vehicle != null) Player.Exit();
            float y = World.Height(x, z);
            if (World.NaturalWater(x, z, out float level)) y = Mathf.Max(y, level - 1.3f);
            Player.Teleport(new Vector3(x, y + .5f, z));
        }

        public void ReturnToVillage()
        {
            if (Player.Vehicle != null) Player.Exit();
            Player.Teleport(Spawn());
        }

        static bool FindWater(Vector3 near, out Vector3 spot)
        {
            for (float r = 0; r < 220f; r += 4f)
                for (int i = 0; i < 32; i++)
                {
                    float x = near.x + Mathf.Cos(i * .196f) * r, z = near.z + Mathf.Sin(i * .196f) * r;
                    if (World.NaturalWater(x, z, out float level) && World.Height(x, z) < level - 1.3f
                        && World.NaturalWater(x + 3, z, out _) && World.NaturalWater(x - 3, z, out _))
                    {
                        spot = new Vector3(x, level + .3f, z);
                        return true;
                    }
                }
            spot = near;
            return false;
        }

        void SpawnInitialVehicles(SaveData save)
        {
            if (save != null && save.vehicles.Count > 0)
            {
                foreach (var v in save.vehicles) vehicles.Add(Vehicle.Spawn(this, (VehicleKind)v.kind, v.position, v.yaw));
                return;
            }
            var spawn = Spawn();
            vehicles.Add(Vehicle.Spawn(this, VehicleKind.Car, World.OnGround(spawn.x + 9, spawn.z + 3, 1f), 90));
            vehicles.Add(Vehicle.Spawn(this, VehicleKind.Quad, World.OnGround(spawn.x + 8, spawn.z + 8, .8f), 100));
            if (FindWater(spawn, out var lake)) vehicles.Add(Vehicle.Spawn(this, VehicleKind.Boat, lake, 30));
            var pier = System.Array.Find(World.Info.structures, s => s.kind == "pier");
            if (pier != null && FindWater(new Vector3(pier.x + 5, 0, pier.z - 14), out var sea2))
                vehicles.Add(Vehicle.Spawn(this, VehicleKind.Boat, sea2, 180));
        }

        public void SpawnVehicle(VehicleKind kind)
        {
            var forward = Quaternion.Euler(0, Player.Yaw, 0) * Vector3.forward;
            var at = Player.transform.position + forward * 6f + Vector3.up * 1.2f;
            if (kind == VehicleKind.Boat)
            {
                if (!FindWater(at, out at)) { Say("No water deep enough around here."); return; }
            }
            else at.y = Mathf.Max(at.y, World.Height(at.x, at.z) + 1.2f);
            if (vehicles.Count >= 12)
            {
                var old = vehicles.Find(v => !v.Occupied);
                vehicles.Remove(old);
                Destroy(old.gameObject);
            }
            vehicles.Add(Vehicle.Spawn(this, kind, at, Player.Yaw));
            Effects.Dust(at, Color.white, 30, 1.5f);
        }

        public void RecallVehicles()
        {
            var forward = Quaternion.Euler(0, Player.Yaw, 0) * Vector3.forward;
            int i = 0;
            foreach (var v in vehicles)
            {
                if (v.Kind == VehicleKind.Boat) continue;
                var at = Player.transform.position + forward * 6f + Vector3.Cross(Vector3.up, forward) * (i++ * 3f);
                at.y = World.Height(at.x, at.z) + 1f;
                v.transform.position = at;
                v.Recover();
            }
        }

        // ------------------------------------------------------------------ mode, saving, quitting
        public void ToggleMode()
        {
            Creative = !Creative;
            Say(Creative ? "Creative mode: everything is unlimited." : "Survival mode: watch your hunger.");
        }

        public void Save()
        {
            autosave = 45f;
            if (!playing) return;
            var p = Player.Vehicle != null ? Player.Vehicle.transform.position + Vector3.up * 2 : Player.transform.position;
            var data = new SaveData
            {
                creative = Creative, position = p, yaw = Player.Yaw, health = Health, hunger = Hunger, hour = Sky.Hour,
                inventory = Inventory,
                removedPlants = new List<long>(Vegetation.removed),
                destroyed = new List<int>(Structures.destroyed),
                openedChests = new List<int>(Structures.opened),
            };
            foreach (var v in vehicles)
                data.vehicles.Add(new VehicleState { kind = (int)v.Kind, position = v.transform.position, yaw = v.transform.eulerAngles.y });
            try
            {
                Terrain.Edits.Save(SaveData.EditsPath);
                Water.Save(SaveData.FloodPath);
                data.Write();
            }
            catch (System.Exception e) { Debug.LogException(e); }
        }

        void OnApplicationPause(bool paused) { if (paused) Save(); }
        void OnApplicationQuit() => Save();

        public void QuitToTitle()
        {
            Save();
            playing = false;
            InputHub.Release();
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        // ------------------------------------------------------------------ remote control for automated tests
        // Test builds only: a "test.txt" file moves the camera or triggers an action.
#if DEVELOPMENT_BUILD || SOLARIA_TEST
        const bool Testable = true;
#else
        static readonly bool Testable = false;
#endif
        string pending;
        float nextTest;

        static string TestPath => Path.Combine(Application.persistentDataPath, "test.txt");

        static string TestCommand() => Testable && File.Exists(TestPath) ? File.ReadAllText(TestPath) : null;

        // stands in front of the nearest tree, chest or door, and looks at it
        void Near(string what)
        {
            var from = Player.transform.position;
            Component best = null;
            var found = what == "chest" ? (Component[])FindObjectsByType<Chest>() : what == "door" ? (Component[])FindObjectsByType<Door>() : FindObjectsByType<PlantRef>();
            foreach (var c in found)
            {
                if (what == "tree" && !Plants.IsTree(((PlantRef)c).plant)) continue;
                if (best == null || (c.transform.position - from).sqrMagnitude < (best.transform.position - from).sqrMagnitude) best = c;
            }
            if (best == null) { Debug.Log("[test] nothing found: " + what); return; }
            var target = best.TryGetComponent(out Collider col) ? col.bounds.center : best.transform.position;
            if (what == "tree") target.y = best.transform.position.y + 1.4f;
            var away = best.transform.forward;
            away.y = 0;
            var stand = target + away.normalized * 2.2f;
            stand.y = World.Height(stand.x, stand.z);
            Player.Teleport(stand + Vector3.up * .1f);
            var d = target - (stand + Vector3.up * 1.6f);
            Player.Yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            Player.Pitch = -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            Debug.Log($"[test] facing {what} {target}");
        }

        void RunTest()
        {
            if (!Testable || (nextTest -= Time.unscaledDeltaTime) > 0) return;
            nextTest = .5f;
            var text = TestCommand();
            if (text == null || text == pending) return;
            pending = text;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var line in text.Split('\n'))
            {
                var a = line.Trim().Split(' ');
                float N(int i) => float.Parse(a[i], inv);
                switch (a[0])
                {
                    case "mute": AudioListener.volume = 0; break;
                    case "shaders": Settings.Shaders = N(1) > 0; ApplySettings(); break;
                    case "near": Near(a[1]); break;
                    case "mode": ToggleMode(); break;
                    case "craft": Gain(wood: 40, stone: 40, crystal: 10); foreach (Tool k in System.Enum.GetValues(typeof(Tool))) Inventory.Craft(k); break;
                    case "save": Save(); break;
                    case "quit": File.Delete(TestPath); QuitToTitle(); break;
                    case "state":
                    {
                        var p = Player.transform.position;
                        var v = Player.Vehicle;
                        Debug.Log($"[test] pos {p.x:0.0} {p.y:0.00} {p.z:0.0} ground {World.Height(p.x, p.z):0.00} swim {Player.Swimming} vehicle {(v == null ? "-" : v.Kind + " " + v.Speed.ToString("0.0"))} " +
                                  $"creative {Creative} health {Health:0} hunger {Hunger:0.0} dirt {Inventory.dirt:0.0} wood {Inventory.wood} stone {Inventory.stone} crystal {Inventory.crystal} fruit {Inventory.fruit} " +
                                  $"tools {Inventory.tool[0]}{Inventory.tool[1]}{Inventory.tool[2]} blocks {Terrain.Edits.chunks.Count} water {(Water.Submerged(p + Vector3.up * .3f, out float l) ? l.ToString("0.0") : "-")} vehicles " +
                                  string.Join(" ", vehicles.ConvertAll(o => $"{o.Kind}@{o.transform.position.x:0},{o.transform.position.y:0.0},{o.transform.position.z:0}")));
                        break;
                    }
                    case "tp": TeleportTo(N(1), N(2)); break;
                    case "hour": Sky.Hour = N(1); break;
                    case "look": Player.Yaw = N(1); Player.Pitch = N(2); break;
                    case "flood": Debug.Log("[test] " + Water.FloodStats()); break;
                    case "dig":
                    case "fill":
                    {
                        var at = Player.transform.position + Quaternion.Euler(0, Player.Yaw, 0) * Vector3.forward * N(1);
                        at.y = World.Height(at.x, at.z) - N(2);
                        Terrain.Brush(at, N(3), a[0] == "fill");
                        break;
                    }
                    case "weather": Sky.Set((Weather)(int)N(1), true); break;
                    case "preset": Settings.Preset = (Preset)(int)N(1); Settings.FpsLimit = 0; ApplySettings(); break;
                    case "drive": if (vehicles.Count > (int)N(1)) { Player.Teleport(vehicles[(int)N(1)].transform.position + Vector3.up); Player.Enter(vehicles[(int)N(1)]); } break;
                    case "exit": Player.Exit(); break;
                    case "menu": hud.OpenPause(); break;
                    case "map": hud.OpenMap(); break;
                    case "close": hud.CloseMenu(); break;
                }
            }
        }
    }
}

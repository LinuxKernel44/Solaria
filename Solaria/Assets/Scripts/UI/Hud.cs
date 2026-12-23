using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Solaria
{
    /// <summary>The whole interface, built from code.</summary>
    public sealed class Hud : MonoBehaviour
    {
        static readonly Color Panel = new Color(.06f, .13f, .16f, .93f), ButtonColor = new Color(.1f, .22f, .27f, .62f),
            Accent = new Color(1f, .8f, .26f, 1f), Light = new Color(.96f, .97f, .94f, 1f);

        public bool MenuOpen => menu != null;

        Game game;
        Font font;
        Sprite circle;
        RectTransform root, safe, controls, menu;
        Text info, toast, fpsText;
        Image healthFill, hungerFill;
        GameObject interactButton, eatButton, toolButtons, placeButton, survivalBars, crosshair;
        Text interactLabel, actionLabel, jumpLabel;
        readonly Image[] toolBack = new Image[3];
        float toastTime, fps = 60;
        bool updateAnnounced;

        public static Hud Create(Game game)
        {
            var go = new GameObject("interface");
            var hud = go.AddComponent<Hud>();
            hud.game = game;
            hud.Init();
            return hud;
        }

        void Init()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            circle = Circle();
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;
            gameObject.AddComponent<GraphicRaycaster>();
            root = (RectTransform)transform;
            if (EventSystem.current == null)
            {
                var es = new GameObject("events");
                es.AddComponent<EventSystem>();
                es.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
            }
            safe = Stretch(Node("safe area", root));
            var area = Screen.safeArea;
            safe.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
            safe.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);
        }

        static Sprite Circle()
        {
            const int n = 128;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                float edge = Mathf.Clamp01((1f - d) * n / 4f);
                float rim = d > .9f ? 1f : .78f;
                pixels[y * n + x] = new Color32(255, 255, 255, (byte)(255 * edge * rim));
            }
            t.SetPixels32(pixels);
            t.Apply();
            return Sprite.Create(t, new Rect(0, 0, n, n), Vector2.one / 2);
        }

        // ------------------------------------------------------------------ building blocks
        static RectTransform Node(string name, Transform parent)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false);
            return r;
        }

        static RectTransform Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
            return r;
        }

        static RectTransform Place(RectTransform r, Vector2 anchor, Vector2 position, Vector2 size)
        {
            r.anchorMin = r.anchorMax = anchor;
            r.pivot = new Vector2(.5f, .5f);
            r.anchoredPosition = position;
            r.sizeDelta = size;
            return r;
        }

        Image Box(Transform parent, Color color, Sprite sprite = null, bool raycast = true)
        {
            var r = Node("box", parent);
            var image = r.gameObject.AddComponent<Image>();
            image.color = color;
            image.sprite = sprite;
            image.raycastTarget = raycast;
            return image;
        }

        Text Label(Transform parent, string text, int size, TextAnchor align = TextAnchor.MiddleCenter, Color? color = null)
        {
            var r = Node("text", parent);
            var t = r.gameObject.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.text = text;
            t.alignment = align;
            t.color = color ?? Light;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            var shadow = r.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, .65f);
            shadow.effectDistance = new Vector2(2, -2);
            Stretch(r);
            return t;
        }

        Image Button(Transform parent, string text, Vector2 anchor, Vector2 position, Vector2 size, Action click, int fontSize = 34, Color? color = null)
        {
            var image = Box(parent, color ?? ButtonColor);
            Place(image.rectTransform, anchor, position, size);
            var b = image.gameObject.AddComponent<Button>();
            b.onClick.AddListener(() => { Sfx.Play(Sfx.Sound.Pop, .5f); click(); });
            var label = Label(image.transform, text, fontSize, TextAnchor.MiddleCenter, color == Accent ? new Color(.12f, .09f, .02f) : Light);
            if (color == Accent) label.GetComponent<Shadow>().enabled = false;
            return image;
        }

        HoldButton Round(Transform parent, string text, Vector2 anchor, Vector2 position, float size, Action<bool> held, Action pressed = null, bool looks = false)
        {
            var image = Box(parent, ButtonColor, circle);
            Place(image.rectTransform, anchor, position, new Vector2(size, size));
            var h = image.gameObject.AddComponent<HoldButton>();
            h.Held = held;
            h.Pressed = pressed;
            h.looks = looks;
            Label(image.transform, text, Mathf.RoundToInt(size * .14f)).horizontalOverflow = HorizontalWrapMode.Overflow;
            return h;
        }

        // ------------------------------------------------------------------ title and loading screens
        public void ShowTitle(bool canContinue, Action<bool, bool> start)
        {
            var screen = Stretch(Box(root, Color.black).rectTransform);
            var map = Resources.Load<Texture2D>("map");
            var art = Node("map", screen).gameObject.AddComponent<RawImage>();
            art.texture = map;
            art.color = new Color(.55f, .6f, .65f);
            Place(art.rectTransform, new Vector2(.5f, .5f), Vector2.zero, new Vector2(2500, 2500));
            var title = Label(screen, "SOLARIA", 170, TextAnchor.MiddleCenter, Accent);
            Place(title.rectTransform, new Vector2(.5f, .5f), new Vector2(0, 280), new Vector2(1400, 220));
            title.fontStyle = FontStyle.Bold;

            void Go(bool creative, bool fresh)
            {
                CloseMenu();
                Destroy(screen.gameObject);
                start(creative, fresh);
            }
            float y = 40;
            if (canContinue)
            {
                Button(screen, "Continue", new Vector2(.5f, .5f), new Vector2(0, y), new Vector2(620, 110), () => Go(false, false), 42, Accent);
                y -= 135;
            }
            // starting over erases the save: ask for confirmation
            void Fresh(bool creative)
            {
                if (!canContinue) { Go(creative, true); return; }
                var ask = Stretch(Box(screen, Panel).rectTransform);
                var t = Label(ask, "Starting a new game erases your saved game.", 40);
                Place(t.rectTransform, new Vector2(.5f, .5f), new Vector2(0, 130), new Vector2(1500, 120));
                Button(ask, "Erase and start", new Vector2(.5f, .5f), new Vector2(0, -20), new Vector2(620, 110), () => Go(creative, true), 38, Accent);
                Button(ask, "Cancel", new Vector2(.5f, .5f), new Vector2(0, -155), new Vector2(620, 100), () => Destroy(ask.gameObject), 38);
            }
            Button(screen, "New game: Creative", new Vector2(.5f, .5f), new Vector2(0, y), new Vector2(620, 110), () => Fresh(true), 38);
            Button(screen, "New game: Survival", new Vector2(.5f, .5f), new Vector2(0, y - 135), new Vector2(620, 110), () => Fresh(false), 38);
            Button(screen, "Updates", new Vector2(1, 0), new Vector2(-200, 90), new Vector2(300, 96), () => OpenUpdates(CloseMenu), 32);
            var watcher = screen.gameObject.AddComponent<UpdateWatcher>();
            watcher.offer = () => OpenUpdates(CloseMenu);
        }

        public Action ShowLoading()
        {
            var screen = Stretch(Box(root, new Color(.05f, .2f, .3f, 1f)).rectTransform);
            Label(screen, "Solaria\n\nThe island is waking up…", 60);
            return () => Destroy(screen.gameObject);
        }

        // ------------------------------------------------------------------ in game
        public void BuildControls()
        {
            controls = Stretch(Node("controls", safe));

            var look = Box(controls, Color.clear);
            Stretch(look.rectTransform);
            look.gameObject.AddComponent<LookArea>();

            var pad = Box(controls, Color.clear);
            pad.rectTransform.anchorMin = Vector2.zero;
            pad.rectTransform.anchorMax = new Vector2(.42f, .72f);
            pad.rectTransform.offsetMin = pad.rectTransform.offsetMax = Vector2.zero;
            var stick = pad.gameObject.AddComponent<Joystick>();
            stick.ring = Place(Box(controls, new Color(1, 1, 1, .16f), circle, false).rectTransform, Vector2.zero, new Vector2(260, 260), new Vector2(260, 260));
            stick.knob = Place(Box(controls, new Color(1, 1, 1, .5f), circle, false).rectTransform, Vector2.zero, new Vector2(260, 260), new Vector2(110, 110));

            var br = new Vector2(1, 0);
            var action = Round(controls, "DIG", br, new Vector2(-230, 250), 240, v => InputHub.TouchAction = v, looks: true);
            actionLabel = action.GetComponentInChildren<Text>();
            var jump = Round(controls, "JUMP", br, new Vector2(-140, 500), 175, v => InputHub.TouchJump = v, looks: true);
            jumpLabel = jump.GetComponentInChildren<Text>();
            placeButton = Round(controls, "FILL", br, new Vector2(-470, 160), 175, v => InputHub.TouchPlace = v, looks: true).gameObject;
            var interact = Round(controls, "", br, new Vector2(-430, 420), 180, null, () => InputHub.TouchInteract = true);
            interactButton = interact.gameObject;
            interactLabel = interact.GetComponentInChildren<Text>();

            var tools = Stretch(Node("tools", controls));
            tools.GetComponent<RectTransform>().SetAsLastSibling();
            toolButtons = tools.gameObject;
            string[] names = { "Shovel", "Axe", "Pickaxe" };
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                toolBack[i] = Button(tools, names[i], new Vector2(.5f, 0), new Vector2((i - 1) * 205, 70), new Vector2(190, 92), () => game.Tools.Select((Tool)k), 30);
            }

            Button(controls, "MENU", new Vector2(1, 1), new Vector2(-100, -65), new Vector2(160, 90), () => InputHub.TouchMenu = true, 30);
            Button(controls, "MAP", new Vector2(1, 1), new Vector2(-280, -65), new Vector2(160, 90), OpenMap, 30);
            eatButton = Button(controls, "Eat", new Vector2(0, 1), new Vector2(120, -250), new Vector2(190, 80), game.Eat, 28).gameObject;

            info = Label(controls, "", 30, TextAnchor.UpperLeft);
            Place(info.rectTransform, new Vector2(0, 1), new Vector2(380, -115), new Vector2(720, 160));
            survivalBars = Node("gauges", controls).gameObject;
            Stretch((RectTransform)survivalBars.transform);
            healthFill = Bar(survivalBars.transform, new Color(.9f, .25f, .22f), -34);
            hungerFill = Bar(survivalBars.transform, new Color(.95f, .66f, .2f), -66);

            var dot = Box(controls, new Color(1, 1, 1, .8f), circle, false);
            Place(dot.rectTransform, new Vector2(.5f, .5f), Vector2.zero, new Vector2(12, 12));
            crosshair = dot.gameObject;
            toast = Label(controls, "", 36);
            Place(toast.rectTransform, new Vector2(.5f, 1), new Vector2(0, -190), new Vector2(1100, 120));
            fpsText = Label(controls, "", 24, TextAnchor.UpperRight, new Color(1, 1, 1, .65f));
            Place(fpsText.rectTransform, new Vector2(1, 1), new Vector2(-190, -135), new Vector2(340, 40));
        }

        Image Bar(Transform parent, Color color, float y)
        {
            var back = Box(parent, new Color(0, 0, 0, .45f), null, false);
            Place(back.rectTransform, new Vector2(0, 1), new Vector2(200, y), new Vector2(360, 22));
            var fill = Box(back.transform, color, null, false);
            Stretch(fill.rectTransform);
            return fill;
        }

        public void Say(string message, float seconds = 3.5f)
        {
            if (toast == null) return;
            toast.text = message;
            toastTime = seconds;
        }

        public void Tick(string interaction)
        {
            if (controls == null) return;
            bool touch = !InputHub.UsingGamepad;
            bool driving = game.Player.Vehicle != null;
            // SetActive does nothing if the state does not change
            jumpLabel.transform.parent.gameObject.SetActive(touch);
            interactButton.SetActive(touch && interaction != null);
            interactLabel.text = interaction ?? "";
            placeButton.SetActive(touch && !driving);
            toolButtons.SetActive(!driving);
            crosshair.SetActive(!driving);
            actionLabel.transform.parent.gameObject.SetActive(touch && !driving);
            jumpLabel.text = driving ? "BRAKE" : game.Player.Swimming ? "SWIM UP" : "JUMP";
            if (!driving) actionLabel.text = game.Tools.Selected == Tool.Shovel ? "DIG" : "HIT";
            for (int i = 0; i < 3; i++) toolBack[i].color = i == (int)game.Tools.Selected ? new Color(1f, .72f, .18f, .8f) : ButtonColor;

            var inv = game.Inventory;
            var p = game.Player.transform.position;
            float depth = World.Height(p.x, p.z) - p.y;
            string where = $"{(char)('A' + Mathf.Clamp((int)(p.x / 512), 0, 7))}{8 - Mathf.Clamp((int)(p.z / 512), 0, 7)}";
            where += depth > 3 ? $"  •  {depth * Feet:#,0} ft underground" : $"  •  elev. {Mathf.Max(0, p.y) * Feet:#,0} ft";
            where += "  •  " + Clock((int)game.Sky.Hour);
            info.text = game.Creative
                ? "Creative mode\n" + where
                : $"Dirt {inv.dirt * CubicYards:0} yd³   Stone {inv.stone}   Wood {inv.wood}\nCrystals {inv.crystal}   Fruit {inv.fruit}\n" + where;
            survivalBars.SetActive(!game.Creative);
            info.rectTransform.anchoredPosition = new Vector2(380, game.Creative ? -110 : -170);
            eatButton.SetActive(!game.Creative && inv.fruit > 0 && game.Hunger < 95);
            healthFill.rectTransform.anchorMax = new Vector2(game.Health / 100f, 1);
            hungerFill.rectTransform.anchorMax = new Vector2(game.Hunger / 100f, 1);

            var updater = Updater.Instance;
            if (!updateAnnounced && updater.Now == Updater.State.Available)
            {
                updateAnnounced = true;
                Say($"Solaria {updater.Latest} is available: Menu > Settings > Check for updates", 7f);
            }
            toastTime -= Time.unscaledDeltaTime;
            toast.color = new Color(Light.r, Light.g, Light.b, Mathf.Clamp01(toastTime));
            toast.GetComponent<Shadow>().effectColor = new Color(0, 0, 0, .65f * Mathf.Clamp01(toastTime));
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(.001f, Time.unscaledDeltaTime), .05f);
            fpsText.text = $"{fps:0} FPS";
        }

        // a labeled on/off switch
        void Switch(Transform parent, string text, Vector2 position, Vector2 size, bool on, Action toggle)
        {
            var row = Button(parent, "", new Vector2(.5f, 1), position, size, toggle, 32);
            var label = Label(row.transform, text, 32, TextAnchor.MiddleLeft);
            label.rectTransform.offsetMin = new Vector2(40, 0);
            var track = Box(row.transform, on ? Accent : new Color(.35f, .42f, .45f, 1f), null, false);
            Place(track.rectTransform, new Vector2(1, .5f), new Vector2(-190, 0), new Vector2(130, 58));
            var knob = Box(track.transform, Color.white, circle, false);
            Place(knob.rectTransform, new Vector2(.5f, .5f), new Vector2(on ? 34 : -34, 0), new Vector2(54, 54));
            var state = Label(row.transform, on ? "ON" : "OFF", 28, TextAnchor.MiddleRight);
            state.rectTransform.offsetMax = new Vector2(-28, 0);
        }

        const float Feet = 3.28084f, CubicYards = 1.30795f;    // the world is in meters, the screen in US units

        static string Clock(int hour) => $"{(hour + 11) % 12 + 1} {(hour < 12 ? "AM" : "PM")}";

        // ------------------------------------------------------------------ menus
        RectTransform OpenMenu(string title)
        {
            CloseMenu();
            menu = Stretch(Box(root, Panel).rectTransform);
            if (controls != null) controls.gameObject.SetActive(false);
            InputHub.Release();
            var t = Label(menu, title, 58, TextAnchor.MiddleCenter, Accent);
            Place(t.rectTransform, new Vector2(.5f, 1), new Vector2(0, -80), new Vector2(1400, 100));
            return menu;
        }

        public void CloseMenu()
        {
            if (menu != null) Destroy(menu.gameObject);
            menu = null;
            if (controls != null) controls.gameObject.SetActive(true);
        }

        void Grid(RectTransform parent, IList<(string label, Action click)> items, int columns, float top, Vector2 size)
        {
            for (int i = 0; i < items.Count; i++)
            {
                int row = i / columns, col = i % columns;
                var (label, click) = items[i];
                Button(parent, label, new Vector2(.5f, 1),
                    new Vector2((col - (columns - 1) / 2f) * (size.x + 30), -top - row * (size.y + 26)), size, click, 32);
            }
        }

        void Back(RectTransform parent) =>
            Button(parent, "Back", new Vector2(.5f, 0), new Vector2(0, 90), new Vector2(420, 96), OpenPause, 36, Accent);

        public void OpenPause()
        {
            var m = OpenMenu("Pause");
            var items = new List<(string, Action)>
            {
                ("Resume", CloseMenu),
                ("Map", OpenMap),
                ("Craft tools", OpenCraft),
                ("Settings", OpenSettings),
            };
            if (game.Creative)
            {
                items.Add(("Spawn", OpenSpawn));
                items.Add(("Weather and time", OpenWeather));
            }
            items.Add((game.Creative ? "Switch to Survival" : "Switch to Creative", () => { game.ToggleMode(); OpenPause(); }));
            items.Add(("Return to village", () => { game.ReturnToVillage(); CloseMenu(); }));
            items.Add(("Save and quit", game.QuitToTitle));
            Grid(m, items, 2, 230, new Vector2(560, 100));
        }

        void OpenCraft()
        {
            var m = OpenMenu("Craft");
            var inv = game.Inventory;
            var have = Label(m, $"Wood {inv.wood}   •   Stone {inv.stone}   •   Crystals {inv.crystal}", 36);
            Place(have.rectTransform, new Vector2(.5f, 1), new Vector2(0, -180), new Vector2(1200, 60));
            var items = new List<(string, Action)>();
            foreach (Tool tool in Enum.GetValues(typeof(Tool)))
            {
                int next = inv.tool[(int)tool] + 1;
                if (next > 2) { items.Add((Inventory.ToolNames[(int)tool][2] + " ✓", () => { })); continue; }
                var c = Inventory.CostOf(next);
                var t = tool;
                string cost = $"wood {c.wood}, stone {c.stone}" + (c.crystal > 0 ? $", crystals {c.crystal}" : "");
                items.Add(($"{Inventory.ToolNames[(int)tool][next]}\n{cost}", () =>
                {
                    if (inv.Craft(t)) Sfx.Play(Sfx.Sound.Pop);
                    else game.Say("Not enough materials.");
                    OpenCraft();
                }));
            }
            Grid(m, items, 1, 320, new Vector2(900, 140));
            if (game.Creative)
            {
                var note = Label(m, "In Creative mode your tools are already fully upgraded.", 30);
                Place(note.rectTransform, new Vector2(.5f, 0), new Vector2(0, 210), new Vector2(1200, 50));
            }
            Back(m);
        }

        void OpenSpawn()
        {
            var m = OpenMenu("Spawn");
            var items = new List<(string, Action)>
            {
                ("Car", () => { game.SpawnVehicle(VehicleKind.Car); CloseMenu(); }),
                ("ATV", () => { game.SpawnVehicle(VehicleKind.Quad); CloseMenu(); }),
                ("Boat", () => { game.SpawnVehicle(VehicleKind.Boat); CloseMenu(); }),
                ("Recall my vehicles", () => { game.RecallVehicles(); CloseMenu(); }),
                ("Boom: big crater", () => { CloseMenu(); game.Crater(); }),
                ("Fill my backpack", () => { game.Gain(wood: 50, stone: 80, crystal: 20, fruit: 10); game.Inventory.dirt += 100; CloseMenu(); }),
            };
            Grid(m, items, 2, 240, new Vector2(560, 110));
            Back(m);
        }

        void OpenWeather()
        {
            var m = OpenMenu("Weather and time");
            var items = new List<(string, Action)>();
            for (int i = 0; i < SkyWeather.Names.Length; i++)
            {
                var w = (Weather)i;
                items.Add((SkyWeather.Names[i], () => { game.Sky.Set(w, true); CloseMenu(); }));
            }
            items.Add(("Automatic weather", () => { game.Sky.Frozen = false; CloseMenu(); }));
            foreach (int h in new[] { 8, 12, 17 })
                items.Add((Clock(h), () => { game.Sky.Hour = h; CloseMenu(); }));
            Grid(m, items, 3, 240, new Vector2(470, 110));
            Back(m);
        }

        void OpenSettings()
        {
            var m = OpenMenu("Settings");
            void Changed() { Settings.Save(); game.ApplySettings(); OpenSettings(); }
            int[] limits = { 30, 60, 90, 120, 0 };
            var items = new List<(string, Action)>
            {
                ("Graphics: " + Settings.PresetNames[(int)Settings.Preset], () =>
                {
                    Settings.Preset = (Preset)(((int)Settings.Preset + 1) % 4);
                    if (Settings.Preset == Preset.Smooth) Settings.FpsLimit = 120;
                    if (Settings.Preset == Preset.Quality) Settings.FpsLimit = 60;
                    if (Settings.Preset == Preset.Max) Settings.FpsLimit = 0;
                    Changed();
                }),
                ("Frame rate limit: " + (Settings.FpsLimit == 0 ? "none" : Settings.FpsLimit + " FPS"), () =>
                {
                    Settings.FpsLimit = limits[(Array.IndexOf(limits, Settings.FpsLimit) + 1) % limits.Length];
                    Changed();
                }),
                ($"Look sensitivity: {Settings.Sensitivity:0.0}", () => { Settings.Sensitivity = Settings.Sensitivity >= 2f ? .5f : Settings.Sensitivity + .25f; Changed(); }),
                ($"Volume: {Settings.Volume * 100:0}%", () => { Settings.Volume = Settings.Volume >= .99f ? 0 : Settings.Volume + .2f; Changed(); }),
                ("Vertical look: " + (Settings.InvertY ? "inverted" : "normal"), () => { Settings.InvertY = !Settings.InvertY; Changed(); }),
            };
            var updater = Updater.Instance;
            Grid(m, items, 2, 240, new Vector2(720, 100));
            Switch(m, "Advanced shaders", new Vector2(375, -492), new Vector2(720, 100), Settings.Shaders,
                () => { Settings.Shaders = !Settings.Shaders; Changed(); });
            Switch(m, "Auto-check updates", new Vector2(-375, -618), new Vector2(720, 100), Settings.AutoUpdate,
                () => { Settings.AutoUpdate = !Settings.AutoUpdate; Changed(); });
            Button(m, updater.HasUpdate ? $"Update {updater.Latest} available" : "Check for updates", new Vector2(.5f, 1), new Vector2(375, -618), new Vector2(720, 100), () =>
            {
                if (!updater.HasUpdate) updater.Check();
                OpenUpdates(OpenSettings);
            }, 32, updater.HasUpdate ? Accent : (Color?)null);
            var version = Label(m, "Installed version: " + Updater.Current, 30);
            Place(version.rectTransform, new Vector2(.5f, 0), new Vector2(0, 220), new Vector2(900, 50));
            Back(m);
        }

        // ------------------------------------------------------------------ updates
        void OpenUpdates(Action back)
        {
            var updater = Updater.Instance;
            var m = OpenMenu("Updates");
            // nothing behind this screen shows through: it can also open over the title screen
            m.GetComponent<Image>().color = new Color(Panel.r, Panel.g, Panel.b, .98f);
            var installed = Label(m, "Installed version: " + Updater.Current, 34);
            Place(installed.rectTransform, new Vector2(.5f, 1), new Vector2(0, -180), new Vector2(1400, 60));

            string text = updater.Now switch
            {
                Updater.State.Checking => "Checking for updates…",
                Updater.State.UpToDate => "You have the latest version.",
                Updater.State.Available => $"Solaria {updater.Latest} is available ({updater.Size / 1e6f:0} MB).",
                Updater.State.Downloading => $"Downloading…  {updater.Progress * 100:0}%",
                Updater.State.Verifying => "Checking the file…",
                Updater.State.NeedsPermission => "Android needs your permission to let Solaria install its updates.\nAllow it, then come back to the game.",
                Updater.State.Ready => $"Solaria {updater.Latest} is ready to install.",
                Updater.State.Installing => "Confirm in the Android window, and answer Google Play Protect if it asks.\nThe game closes when the update is installed: open it again. Your save is kept.",
                Updater.State.Failed => updater.Error,
                _ => "Tap Check for updates.",
            };
            var status = Label(m, text, 38, TextAnchor.MiddleCenter, updater.Now == Updater.State.Failed ? Accent : Light);
            Place(status.rectTransform, new Vector2(.5f, 1), new Vector2(0, -280), new Vector2(1600, 120));

            if (updater.HasUpdate)
            {
                var notes = Label(m, Plain(updater.Notes), 30, TextAnchor.UpperLeft);
                Place(notes.rectTransform, new Vector2(.5f, 1), new Vector2(0, -570), new Vector2(1300, 420));
                notes.supportRichText = false;
                notes.verticalOverflow = VerticalWrapMode.Truncate;
            }

            (string label, Action click) main = updater.Now switch
            {
                Updater.State.Available => ("Download and install", () => { SaveBeforeUpdate(); updater.Download(); }),
                Updater.State.Downloading => ("Cancel download", updater.CancelDownload),
                Updater.State.NeedsPermission => ("Open Android settings", updater.OpenPermission),
                Updater.State.Ready => ("Install", () => { SaveBeforeUpdate(); updater.Install(); }),
                Updater.State.Installing => ("Try again", updater.Install),
                Updater.State.Failed when updater.HasUpdate => ("Try again", updater.Download),
                Updater.State.Checking or Updater.State.Verifying => (null, null),
                _ => ("Check for updates", updater.Check),
            };
            if (main.label != null)
                Button(m, main.label, new Vector2(.5f, 0), new Vector2(330, 90), new Vector2(620, 96), main.click, 36, Accent);
            Button(m, updater.Now == Updater.State.Available ? "Later" : "Back", new Vector2(.5f, 0),
                new Vector2(main.label != null ? -330 : 0, 90), new Vector2(620, 96), back, 36);

            var panel = m.gameObject.AddComponent<UpdatePanel>();
            panel.status = status;
            panel.shown = updater.Now;
            panel.redraw = () => OpenUpdates(back);
        }

        void SaveBeforeUpdate() => game.Save();

        // release notes are written in Markdown: keep the words only, without the manual install steps
        static string Plain(string notes)
        {
            var text = System.Text.RegularExpressions.Regex.Replace(notes.Replace("\r", ""), @"\[([^\]]*)\]\([^)]*\)", "$1");
            var lines = new List<string>();
            foreach (var line in text.Split('\n'))
            {
                if (line.StartsWith("**Install**")) continue;
                var clean = line.Replace("**", "").Replace("`", "").TrimStart('#', ' ');
                if (clean.StartsWith("- ")) clean = "•  " + clean.Substring(2);
                if (clean.Length > 0 || (lines.Count > 0 && lines[lines.Count - 1].Length > 0)) lines.Add(clean);
            }
            return string.Join("\n", lines);
        }

        public void OpenMap()
        {
            var m = OpenMenu(game.Creative ? "Map — tap a spot to travel there" : "Map");
            var image = Node("island", m).gameObject.AddComponent<RawImage>();
            image.texture = Resources.Load<Texture2D>("map");
            Place(image.rectTransform, new Vector2(.5f, .5f), new Vector2(0, -20), new Vector2(820, 820));
            if (game.Creative)
                image.gameObject.AddComponent<Click>().Clicked = e =>
                {
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(image.rectTransform, e.position, null, out var local);
                    var size = image.rectTransform.rect.size;
                    float x = (local.x / size.x + .5f) * World.Size, z = (local.y / size.y + .5f) * World.Size;
                    CloseMenu();
                    game.TeleportTo(x, z);
                };
            var p = game.Player.transform.position;
            var marker = Box(image.transform, new Color(1f, .15f, .1f), circle, false);
            Place(marker.rectTransform, new Vector2(p.x / World.Size, p.z / World.Size), Vector2.zero, new Vector2(26, 26));
            var nose = Box(marker.transform, Color.white, null, false);
            Place(nose.rectTransform, new Vector2(.5f, .5f), Vector2.zero, new Vector2(7, 30)).pivot = new Vector2(.5f, 0);
            nose.rectTransform.localRotation = Quaternion.Euler(0, 0, -game.Player.Yaw);
            Button(m, "Close", new Vector2(1, .5f), new Vector2(-220, 0), new Vector2(300, 100), CloseMenu, 36, Accent);
        }
    }
}

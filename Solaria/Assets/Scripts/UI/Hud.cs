using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Solaria
{
    /// <summary>Toute l'interface, construite par le code.</summary>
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
                var es = new GameObject("événements");
                es.AddComponent<EventSystem>();
                es.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
            }
            safe = Stretch(Node("zone sûre", root));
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

        // ------------------------------------------------------------------ briques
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
            var r = Node("fond", parent);
            var image = r.gameObject.AddComponent<Image>();
            image.color = color;
            image.sprite = sprite;
            image.raycastTarget = raycast;
            return image;
        }

        Text Label(Transform parent, string text, int size, TextAnchor align = TextAnchor.MiddleCenter, Color? color = null)
        {
            var r = Node("texte", parent);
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

        // ------------------------------------------------------------------ écran titre et chargement
        public void ShowTitle(bool canContinue, Action<bool, bool> start)
        {
            var screen = Stretch(Box(root, Color.black).rectTransform);
            var map = Resources.Load<Texture2D>("carte");
            var art = Node("carte", screen).gameObject.AddComponent<RawImage>();
            art.texture = map;
            art.color = new Color(.55f, .6f, .65f);
            Place(art.rectTransform, new Vector2(.5f, .5f), Vector2.zero, new Vector2(2500, 2500));
            var title = Label(screen, "SOLARIA", 170, TextAnchor.MiddleCenter, Accent);
            Place(title.rectTransform, new Vector2(.5f, .5f), new Vector2(0, 280), new Vector2(1400, 220));
            title.fontStyle = FontStyle.Bold;

            void Go(bool creative, bool fresh)
            {
                Destroy(screen.gameObject);
                start(creative, fresh);
            }
            float y = 40;
            if (canContinue)
            {
                Button(screen, "Continuer", new Vector2(.5f, .5f), new Vector2(0, y), new Vector2(620, 110), () => Go(false, false), 42, Accent);
                y -= 135;
            }
            // recommencer efface la partie : on demande confirmation
            void Fresh(bool creative)
            {
                if (!canContinue) { Go(creative, true); return; }
                var ask = Stretch(Box(screen, Panel).rectTransform);
                var t = Label(ask, "Commencer une nouvelle partie efface la partie enregistrée.", 40);
                Place(t.rectTransform, new Vector2(.5f, .5f), new Vector2(0, 130), new Vector2(1500, 120));
                Button(ask, "Effacer et commencer", new Vector2(.5f, .5f), new Vector2(0, -20), new Vector2(620, 110), () => Go(creative, true), 38, Accent);
                Button(ask, "Annuler", new Vector2(.5f, .5f), new Vector2(0, -155), new Vector2(620, 100), () => Destroy(ask.gameObject), 38);
            }
            Button(screen, "Nouvelle partie : créatif", new Vector2(.5f, .5f), new Vector2(0, y), new Vector2(620, 110), () => Fresh(true), 38);
            Button(screen, "Nouvelle partie : survie", new Vector2(.5f, .5f), new Vector2(0, y - 135), new Vector2(620, 110), () => Fresh(false), 38);
        }

        public Action ShowLoading()
        {
            var screen = Stretch(Box(root, new Color(.05f, .2f, .3f, 1f)).rectTransform);
            Label(screen, "Solaria\n\nL'île se réveille…", 60);
            return () => Destroy(screen.gameObject);
        }

        // ------------------------------------------------------------------ en jeu
        public void BuildControls()
        {
            controls = Stretch(Node("commandes", safe));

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
            var action = Round(controls, "CREUSER", br, new Vector2(-230, 250), 240, v => InputHub.TouchAction = v, looks: true);
            actionLabel = action.GetComponentInChildren<Text>();
            var jump = Round(controls, "SAUT", br, new Vector2(-140, 500), 175, v => InputHub.TouchJump = v, looks: true);
            jumpLabel = jump.GetComponentInChildren<Text>();
            placeButton = Round(controls, "REBOUCHER", br, new Vector2(-470, 160), 175, v => InputHub.TouchPlace = v, looks: true).gameObject;
            var interact = Round(controls, "", br, new Vector2(-430, 420), 180, null, () => InputHub.TouchInteract = true);
            interactButton = interact.gameObject;
            interactLabel = interact.GetComponentInChildren<Text>();

            var tools = Stretch(Node("outils", controls));
            tools.GetComponent<RectTransform>().SetAsLastSibling();
            toolButtons = tools.gameObject;
            string[] names = { "Pelle", "Hache", "Pioche" };
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                toolBack[i] = Button(tools, names[i], new Vector2(.5f, 0), new Vector2((i - 1) * 205, 70), new Vector2(190, 92), () => game.Tools.Select((Tool)k), 30);
            }

            Button(controls, "MENU", new Vector2(1, 1), new Vector2(-100, -65), new Vector2(160, 90), () => InputHub.TouchMenu = true, 30);
            Button(controls, "CARTE", new Vector2(1, 1), new Vector2(-280, -65), new Vector2(160, 90), OpenMap, 30);
            eatButton = Button(controls, "Manger", new Vector2(0, 1), new Vector2(120, -250), new Vector2(190, 80), game.Eat, 28).gameObject;

            info = Label(controls, "", 30, TextAnchor.UpperLeft);
            Place(info.rectTransform, new Vector2(0, 1), new Vector2(380, -115), new Vector2(720, 160));
            survivalBars = Node("jauges", controls).gameObject;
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
            // SetActive ne fait rien si l'état ne change pas
            jumpLabel.transform.parent.gameObject.SetActive(touch);
            interactButton.SetActive(touch && interaction != null);
            interactLabel.text = interaction ?? "";
            placeButton.SetActive(touch && !driving);
            toolButtons.SetActive(!driving);
            crosshair.SetActive(!driving);
            actionLabel.transform.parent.gameObject.SetActive(touch && !driving);
            jumpLabel.text = driving ? "FREIN" : game.Player.Swimming ? "MONTER" : "SAUT";
            if (!driving) actionLabel.text = game.Tools.Selected == Tool.Shovel ? "CREUSER" : "FRAPPER";
            for (int i = 0; i < 3; i++) toolBack[i].color = i == (int)game.Tools.Selected ? new Color(1f, .72f, .18f, .8f) : ButtonColor;

            var inv = game.Inventory;
            var p = game.Player.transform.position;
            float depth = World.Height(p.x, p.z) - p.y;
            string where = $"{(char)('A' + Mathf.Clamp((int)(p.x / 512), 0, 7))}{8 - Mathf.Clamp((int)(p.z / 512), 0, 7)}";
            where += depth > 3 ? $"  •  {depth:0} m sous terre" : $"  •  alt. {Mathf.Max(0, p.y):0} m";
            where += $"  •  {(int)game.Sky.Hour} h";
            info.text = game.Creative
                ? "Mode créatif\n" + where
                : $"Terre {inv.dirt:0} m³   Pierre {inv.stone}   Bois {inv.wood}\nCristaux {inv.crystal}   Fruits {inv.fruit}\n" + where;
            survivalBars.SetActive(!game.Creative);
            info.rectTransform.anchoredPosition = new Vector2(380, game.Creative ? -110 : -170);
            eatButton.SetActive(!game.Creative && inv.fruit > 0 && game.Hunger < 95);
            healthFill.rectTransform.anchorMax = new Vector2(game.Health / 100f, 1);
            hungerFill.rectTransform.anchorMax = new Vector2(game.Hunger / 100f, 1);

            toastTime -= Time.unscaledDeltaTime;
            toast.color = new Color(Light.r, Light.g, Light.b, Mathf.Clamp01(toastTime));
            toast.GetComponent<Shadow>().effectColor = new Color(0, 0, 0, .65f * Mathf.Clamp01(toastTime));
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(.001f, Time.unscaledDeltaTime), .05f);
            fpsText.text = $"{fps:0} images/s";
        }

        // ------------------------------------------------------------------ menus
        RectTransform OpenMenu(string title)
        {
            CloseMenu();
            menu = Stretch(Box(root, Panel).rectTransform);
            controls.gameObject.SetActive(false);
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
            Button(parent, "Retour", new Vector2(.5f, 0), new Vector2(0, 90), new Vector2(420, 96), OpenPause, 36, Accent);

        public void OpenPause()
        {
            var m = OpenMenu("Pause");
            var items = new List<(string, Action)>
            {
                ("Reprendre", CloseMenu),
                ("Carte", OpenMap),
                ("Fabriquer des outils", OpenCraft),
                ("Réglages", OpenSettings),
            };
            if (game.Creative)
            {
                items.Add(("Faire apparaître", OpenSpawn));
                items.Add(("Météo et heure", OpenWeather));
            }
            items.Add((game.Creative ? "Passer en survie" : "Passer en créatif", () => { game.ToggleMode(); OpenPause(); }));
            items.Add(("Revenir au village", () => { game.ReturnToVillage(); CloseMenu(); }));
            items.Add(("Sauver et quitter", game.QuitToTitle));
            Grid(m, items, 2, 230, new Vector2(560, 100));
        }

        void OpenCraft()
        {
            var m = OpenMenu("Fabriquer");
            var inv = game.Inventory;
            var have = Label(m, $"Bois {inv.wood}   •   Pierre {inv.stone}   •   Cristaux {inv.crystal}", 36);
            Place(have.rectTransform, new Vector2(.5f, 1), new Vector2(0, -180), new Vector2(1200, 60));
            var items = new List<(string, Action)>();
            foreach (Tool tool in Enum.GetValues(typeof(Tool)))
            {
                int next = inv.tool[(int)tool] + 1;
                if (next > 2) { items.Add((Inventory.ToolNames[(int)tool][2] + " ✓", () => { })); continue; }
                var c = Inventory.CostOf(next);
                var t = tool;
                string cost = $"bois {c.wood}, pierre {c.stone}" + (c.crystal > 0 ? $", cristaux {c.crystal}" : "");
                items.Add(($"{Inventory.ToolNames[(int)tool][next]}\n{cost}", () =>
                {
                    if (inv.Craft(t)) Sfx.Play(Sfx.Sound.Pop);
                    else game.Say("Il manque des matériaux.");
                    OpenCraft();
                }));
            }
            Grid(m, items, 1, 320, new Vector2(900, 140));
            if (game.Creative)
            {
                var note = Label(m, "En créatif, les outils sont déjà au meilleur niveau.", 30);
                Place(note.rectTransform, new Vector2(.5f, 0), new Vector2(0, 210), new Vector2(1200, 50));
            }
            Back(m);
        }

        void OpenSpawn()
        {
            var m = OpenMenu("Faire apparaître");
            var items = new List<(string, Action)>
            {
                ("Voiture", () => { game.SpawnVehicle(VehicleKind.Car); CloseMenu(); }),
                ("Quad", () => { game.SpawnVehicle(VehicleKind.Quad); CloseMenu(); }),
                ("Bateau", () => { game.SpawnVehicle(VehicleKind.Boat); CloseMenu(); }),
                ("Ramener mes véhicules", () => { game.RecallVehicles(); CloseMenu(); }),
                ("Boum : grand cratère", () => { CloseMenu(); game.Crater(); }),
                ("Remplir mon sac", () => { game.Gain(wood: 50, stone: 80, crystal: 20, fruit: 10); game.Inventory.dirt += 100; CloseMenu(); }),
            };
            Grid(m, items, 2, 240, new Vector2(560, 110));
            Back(m);
        }

        void OpenWeather()
        {
            var m = OpenMenu("Météo et heure");
            var items = new List<(string, Action)>();
            for (int i = 0; i < SkyWeather.Names.Length; i++)
            {
                var w = (Weather)i;
                items.Add((SkyWeather.Names[i], () => { game.Sky.Set(w, true); CloseMenu(); }));
            }
            items.Add(("Météo automatique", () => { game.Sky.Frozen = false; CloseMenu(); }));
            foreach (int h in new[] { 8, 12, 17 })
                items.Add(($"{h} heures", () => { game.Sky.Hour = h; CloseMenu(); }));
            Grid(m, items, 3, 240, new Vector2(470, 110));
            Back(m);
        }

        void OpenSettings()
        {
            var m = OpenMenu("Réglages");
            void Changed() { Settings.Save(); game.ApplySettings(); OpenSettings(); }
            int[] limits = { 30, 60, 90, 120, 0 };
            var items = new List<(string, Action)>
            {
                ("Graphismes : " + Settings.PresetNames[(int)Settings.Preset], () =>
                {
                    Settings.Preset = (Preset)(((int)Settings.Preset + 1) % 4);
                    if (Settings.Preset == Preset.Smooth) Settings.FpsLimit = 120;
                    if (Settings.Preset == Preset.Quality) Settings.FpsLimit = 60;
                    if (Settings.Preset == Preset.Max) Settings.FpsLimit = 0;
                    Changed();
                }),
                ("Limite : " + (Settings.FpsLimit == 0 ? "aucune" : Settings.FpsLimit + " images/s"), () =>
                {
                    Settings.FpsLimit = limits[(Array.IndexOf(limits, Settings.FpsLimit) + 1) % limits.Length];
                    Changed();
                }),
                ($"Sensibilité du regard : {Settings.Sensitivity:0.0}", () => { Settings.Sensitivity = Settings.Sensitivity >= 2f ? .5f : Settings.Sensitivity + .25f; Changed(); }),
                ($"Volume : {Settings.Volume * 100:0} %", () => { Settings.Volume = Settings.Volume >= .99f ? 0 : Settings.Volume + .2f; Changed(); }),
                ("Axe vertical : " + (Settings.InvertY ? "inversé" : "normal"), () => { Settings.InvertY = !Settings.InvertY; Changed(); }),
            };
            Grid(m, items, 1, 240, new Vector2(900, 100));
            Back(m);
        }

        public void OpenMap()
        {
            var m = OpenMenu(game.Creative ? "Carte — touche un endroit pour y aller" : "Carte");
            var image = Node("île", m).gameObject.AddComponent<RawImage>();
            image.texture = Resources.Load<Texture2D>("carte");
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
            Button(m, "Fermer", new Vector2(1, .5f), new Vector2(-220, 0), new Vector2(300, 100), CloseMenu, 36, Accent);
        }
    }
}

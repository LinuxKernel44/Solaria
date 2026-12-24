using System.Collections.Generic;
using UnityEngine;

namespace Solaria
{
    /// <summary>Shovel, axe and pickaxe: the hand-held model and the effect of each swing.</summary>
    public sealed class Tools : MonoBehaviour
    {
        public Tool Selected { get; private set; }
        public float Reach => 4.2f;

        static readonly float[][] DigRadius = { new[] { .85f, 1.15f, 1.6f }, new[] { .5f, .6f, .7f }, new[] { .6f, .8f, 1.05f } };

        Game game;
        Transform holder;
        readonly GameObject[] models = new GameObject[3];
        readonly int[] shownLevel = { -1, -1, -1 };
        float swing = 1f, interval = .42f;
        bool struck = true, placing;
        readonly List<(Plant, Matrix4x4)> fallen = new List<(Plant, Matrix4x4)>();

        public void Init(Game g)
        {
            game = g;
            holder = new GameObject("tool").transform;
            holder.SetParent(g.Player.Cam.transform, false);
            holder.localPosition = new Vector3(.34f, -.33f, .62f);
            Select(Tool.Shovel);
        }

        public void Select(Tool t)
        {
            Selected = t;
            Refresh();
            swing = .7f;
            struck = true;
        }

        void Refresh()
        {
            int i = (int)Selected, level = game.Inventory.tool[i];
            if (game.Creative) level = 2;
            if (shownLevel[i] != level)
            {
                if (models[i] != null) Destroy(models[i]);
                models[i] = Model(Selected, level);
                shownLevel[i] = level;
            }
            for (int k = 0; k < 3; k++)
                if (models[k] != null) models[k].SetActive(k == i);
        }

        // spade blade: dished across, rounded to a point, with its socket
        static void Blade(MeshBuilder b, int layer, Color color, float shine)
        {
            const int across = 6, along = 7;
            Vector3 P(int i, int j)
            {
                float u = i * 2f / across - 1f, v = (float)j / along;
                float round = Mathf.Clamp01((v - .55f) / .45f);
                float half = .092f * Mathf.Sqrt(Mathf.Max(.04f, 1f - round * round));
                return new Vector3(u * half, .27f + v * .27f, -.028f * u * u + .012f * v);
            }
            for (int i = 0; i < across; i++)
            for (int j = 0; j < along; j++)
            {
                var a = P(i, j); var c = P(i + 1, j + 1); var d = P(i, j + 1); var e = P(i + 1, j);
                var tint = color * (j == along - 1 ? 1.12f : i == across / 2 || i == across / 2 - 1 ? .92f : 1f);
                b.Triangle(a, d, c, layer, tint, 3f, shine); b.Triangle(a, c, e, layer, tint, 3f, shine);
                b.Triangle(a, c, d, layer, tint * .8f, 3f, shine); b.Triangle(a, e, c, layer, tint * .8f, 3f, shine);
            }
            b.Tube(new Vector3(0, .19f, 0), new Vector3(0, .31f, -.012f), .027f, .02f, 10, layer, color * .75f, shine, true);
        }

        GameObject Model(Tool tool, int level)
        {
            var b = new MeshBuilder();
            var wood = new Color(.85f, .66f, .45f);
            var head = level == 0 ? new Color(.62f, .45f, .3f) : level == 1 ? new Color(.62f, .65f, .7f) : new Color(.36f, .74f, .92f);
            float shine = level == 0 ? .15f : level == 1 ? .65f : .92f;
            int layer = level == 0 ? Tex.Planks : Tex.Flat;
            b.Tube(new Vector3(0, -.42f, 0), new Vector3(0, .24f, 0), .022f, .022f, 8, Tex.Planks, wood, .25f, true);
            switch (tool)
            {
                case Tool.Shovel:
                    b.Tube(new Vector3(-.07f, -.43f, 0), new Vector3(.07f, -.43f, 0), .022f, .022f, 8, Tex.Planks, wood, .25f, true);
                    Blade(b, layer, head, shine);
                    break;
                case Tool.Axe:
                    b.Box(new Vector3(.075f, .2f, 0), new Vector3(.17f, .11f, .035f), Quaternion.identity, layer, head, shine, 3f);
                    b.Box(new Vector3(.18f, .2f, 0), new Vector3(.05f, .19f, .018f), Quaternion.identity, layer, head, shine, 3f);
                    break;
                case Tool.Pickaxe:
                    // one forged piece: a curved bar thinning to both points, on a socket around the handle
                    const int points = 17;
                    var path = new Vector3[points];
                    var thickness = new float[points];
                    for (int i = 0; i < points; i++)
                    {
                        float t = i / (points - 1f) * 2 - 1;
                        path[i] = new Vector3(t * .26f, .24f - .115f * t * t, 0);
                        thickness[i] = Mathf.Lerp(.03f, .003f, Mathf.Pow(Mathf.Abs(t), 1.4f));
                    }
                    b.Sweep(path, thickness, 8, layer, head, shine);
                    b.Box(new Vector3(0, .232f, 0), new Vector3(.048f, .066f, .052f), Quaternion.identity, layer, head, shine, 3f);
                    break;
            }
            var go = new GameObject(tool.ToString()) { layer = Layers.Player };
            go.transform.SetParent(holder, false);
            go.AddComponent<MeshFilter>().sharedMesh = b.Build(tool.ToString());
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = new[] { game.SurfaceMaterial, game.FoliageMaterial };
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        public void Tick(bool enabledNow)
        {
            holder.gameObject.SetActive(enabledNow);
            if (!enabledNow) return;
            if (InputHub.NextToolPressed) Select((Tool)(((int)Selected + 1) % 3));
            if (InputHub.ToolPressed >= 0) Select((Tool)InputHub.ToolPressed);
            Refresh();

            interval = game.Creative ? .24f : .42f;
            swing += Time.deltaTime / interval;
            if (swing >= 1f && (InputHub.Action || InputHub.Place))
            {
                swing = 0;
                struck = false;
                placing = !InputHub.Action;
            }
            if (!struck && swing >= .45f)
            {
                struck = true;
                if (placing) Refill(); else Strike();
            }
            float k = Mathf.Clamp01(swing);
            float arc = Mathf.Sin(Mathf.Min(1f, k * 1.6f) * Mathf.PI);
            holder.localRotation = Quaternion.Euler(20 + (Selected == Tool.Shovel ? arc * 62 : arc * 75), -28, placing ? arc * 40 : -18 * arc);
            holder.localPosition = new Vector3(.34f - arc * .1f, -.33f + arc * .04f, .62f + arc * .13f);
        }

        bool Aim(out RaycastHit hit, out Ray ray, float reach)
        {
            var cam = game.Player.Cam.transform;
            ray = new Ray(cam.position, cam.forward);
            return Physics.Raycast(ray, out hit, reach, Layers.Hittable, QueryTriggerInteraction.Ignore);
        }

        const int SandLayer = 2;
        const float SandDepth = 20f;                  // as drawn by the terrain shader: sand, then sandstone

        public static Color SoilColor(float depth, int layer)
        {
            if (layer == SandLayer && depth < SandDepth)
                return depth > 12 ? new Color(.66f, .45f, .28f) : Color.Lerp(new Color(.85f, .74f, .5f), new Color(.63f, .52f, .34f), (depth - .6f) / 3.5f);
            if (depth > 250) return new Color(.22f, .21f, .26f);
            if (depth > 9) return new Color(.45f, .42f, .4f);
            if (depth > 3) return new Color(.6f, .38f, .22f);
            if (depth > .6f) return new Color(.42f, .28f, .16f);
            return layer == 2 ? new Color(.85f, .74f, .5f) : layer == 6 ? Color.white : layer == 5 ? new Color(.7f, .4f, .24f) : new Color(.4f, .32f, .18f);
        }

        void Strike()
        {
            if (!Aim(out var hit, out var ray, Reach)) return;
            int level = game.Creative ? 2 : game.Inventory.tool[(int)Selected];

            if (hit.collider.TryGetComponent(out PlantRef plant)) { HitPlant(plant, hit, level); return; }
            if (hit.collider.TryGetComponent(out Piece piece))
            {
                int damage = Selected == Tool.Shovel ? 1 : (Selected == Tool.Axe) == piece.wood ? 3 + 2 * level : 1 + level;
                bool wood = piece.wood, crystal = piece.name == "crystal";
                Sfx.Play(wood ? Sfx.Sound.Chop : Sfx.Sound.Stone);
                if (!game.Structures.Hit(piece, damage, hit.point) || piece.regrows) return;
                if (crystal) game.Gain(crystal: 2);
                else if (wood) game.Gain(wood: 2);
                else game.Gain(stone: 2);
                return;
            }
            if (hit.collider.gameObject.layer != Layers.Terrain) return;

            float radius = DigRadius[(int)Selected][level];
            if (Selected == Tool.Axe) radius = .45f;
            var center = hit.point + ray.direction * radius * .38f;
            float depth = World.Height(hit.point.x, hit.point.z) - hit.point.y;
            int layer = World.DominantLayer(hit.point.x, hit.point.z);
            if (center.y - radius < World.BedrockY + .5f && hit.point.y < World.BedrockY + 1f)
            {
                game.Say("Bedrock: you cannot go any deeper.");
                Sfx.Play(Sfx.Sound.Stone);
                return;
            }
            var result = game.Terrain.Brush(center, radius, false);
            if (result.removed <= 0) return;
            var color = SoilColor(depth, layer);
            bool sand = layer == SandLayer && depth < SandDepth;
            game.Effects.Dust(hit.point, color, sand ? 26 : 14, radius * .6f);
            if (!sand) game.Effects.Debris(hit.point + hit.normal * .2f, Vector3.one * radius * .5f, color, 3, .12f);   // no pebbles in sand
            Sfx.Play(depth > (sand ? SandDepth : 9) ? Sfx.Sound.Stone : Sfx.Sound.Dig);
            game.Excavated(result, sand ? 0 : depth);               // sand yields no stone
        }

        void HitPlant(PlantRef plant, RaycastHit hit, int level)
        {
            bool rock = plant.plant == Plant.Rock;
            bool right = rock ? Selected == Tool.Pickaxe : Selected == Tool.Axe;
            Sfx.Play(rock ? Sfx.Sound.Stone : Sfx.Sound.Chop);
            game.Effects.Dust(hit.point, rock ? new Color(.6f, .58f, .55f) : new Color(.7f, .52f, .32f), 8, .15f);
            if (!game.DamagePlant(plant, right ? 2 + level * 2 : 1)) return;
            var kind = plant.plant;
            if (!game.Vegetation.Remove(plant, out var matrix)) return;
            Vector3 at = matrix.GetColumn(3);
            if (rock)
            {
                game.Effects.Debris(at + Vector3.up * .6f, Vector3.one * .8f, new Color(.68f, .66f, .62f), 12, .35f);
                game.Gain(stone: 6);
            }
            else
            {
                game.Effects.Fell(game.Vegetation.MeshOf(kind), matrix, at - game.Player.transform.position);
                game.Gain(wood: kind == Plant.Cactus || kind == Plant.Bush ? 1 : 5, fruit: kind == Plant.Apple ? 4 : 0);
            }
        }

        void Refill()
        {
            if (!game.Creative && game.Inventory.dirt < .2f) { game.Say("Out of dirt: dig first."); return; }
            if (!Aim(out var hit, out var ray, Reach + 3f) || hit.collider.gameObject.layer != Layers.Terrain) return;
            float radius = 1f;
            var center = hit.point - ray.direction * radius * .25f;
            // don't bury yourself
            var feet = game.Player.transform.position;
            var closest = new Vector3(feet.x, Mathf.Clamp(center.y, feet.y, feet.y + 1.8f), feet.z);
            if ((closest - center).magnitude < radius + .2f) return;
            var result = game.Terrain.Brush(center, radius, true, game.Creative ? float.MaxValue : game.Inventory.dirt);
            if (result.added <= 0) { game.Say("You cannot fill above the original ground."); return; }
            if (!game.Creative) game.Inventory.dirt = Mathf.Max(0, game.Inventory.dirt - result.added);
            game.Effects.Dust(hit.point, new Color(.45f, .32f, .2f), 10, .6f);
            Sfx.Play(Sfx.Sound.Dig, .7f, .75f);
        }
    }
}

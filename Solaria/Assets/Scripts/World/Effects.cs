using System.Collections.Generic;
using UnityEngine;

namespace Solaria
{
    /// <summary>Poussière, éclats qui roulent au sol, arbres qui tombent.</summary>
    public sealed class Effects : MonoBehaviour
    {
        public Material particle, surface, foliage;
        ParticleSystem dust;
        Mesh chip;
        readonly Queue<GameObject> debris = new Queue<GameObject>();
        readonly Dictionary<Color32, Mesh> chips = new Dictionary<Color32, Mesh>();
        struct Falling { public Transform t; public Vector3 pivot, axis; public float age; }
        readonly List<Falling> falling = new List<Falling>();

        public static ParticleSystem NewSystem(Transform parent, string name, Material material, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = 0;
            var shape = ps.shape;
            shape.enabled = false;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
            return ps;
        }

        public void Init()
        {
            dust = NewSystem(transform, "poussière", particle, 600);
            var main = dust.main;
            main.gravityModifier = .35f;
            var fade = dust.colorOverLifetime;
            fade.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(.9f, 0), new GradientAlphaKey(0, 1) });
            fade.color = g;
            dust.Play();
        }

        public void Dust(Vector3 at, Color color, int count, float spread = .5f)
        {
            var p = new ParticleSystem.EmitParams();
            for (int i = 0; i < count; i++)
            {
                p.position = at + Random.insideUnitSphere * spread;
                p.velocity = Random.insideUnitSphere * 1.6f + Vector3.up * .8f;
                p.startSize = Random.Range(.08f, .45f);
                p.startLifetime = Random.Range(.5f, 1.2f);
                p.startColor = color * Random.Range(.8f, 1.15f);
                dust.Emit(p, 1);
            }
        }

        Mesh Chip(Color color)
        {
            Color32 key = color;
            if (chips.TryGetValue(key, out var mesh)) return mesh;
            var b = new MeshBuilder();
            b.Rock(Vector3.zero, Vector3.one * .5f, chips.Count + 3, color, 3, Tex.Stone);
            return chips[key] = b.Build("éclat");
        }

        /// <summary>Morceaux physiques qui tombent, roulent et restent un moment au sol.</summary>
        public void Debris(Vector3 at, Vector3 spread, Color color, int count, float size)
        {
            for (int i = 0; i < count; i++)
            {
                while (debris.Count >= 70) Destroy(debris.Dequeue());
                var go = new GameObject("débris") { layer = Layers.Debris };
                go.transform.SetParent(transform, false);
                go.transform.position = at + Vector3.Scale(Random.insideUnitSphere, spread);
                go.transform.rotation = Random.rotation;
                go.transform.localScale = new Vector3(Random.Range(.6f, 1.4f), Random.Range(.4f, 1f), Random.Range(.6f, 1.4f)) * size;
                go.AddComponent<MeshFilter>().sharedMesh = Chip(color);
                go.AddComponent<MeshRenderer>().sharedMaterials = new[] { surface, foliage };
                go.AddComponent<SphereCollider>().radius = .42f;
                var body = go.AddComponent<Rigidbody>();
                body.mass = .5f;
                body.linearVelocity = Random.insideUnitSphere * 2.5f + Vector3.up * 1.5f;
                body.angularVelocity = Random.insideUnitSphere * 6f;
                debris.Enqueue(go);
                Destroy(go, 14f + Random.value * 4f);
            }
        }

        public void Fell(Mesh mesh, Matrix4x4 matrix, Vector3 away)
        {
            var go = new GameObject("chute");
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(matrix.GetColumn(3), matrix.rotation);
            go.transform.localScale = matrix.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { surface, foliage };
            away.y = 0;
            var axis = Vector3.Cross(Vector3.up, away.sqrMagnitude > .01f ? away.normalized : Vector3.forward);
            falling.Add(new Falling { t = go.transform, pivot = go.transform.position, axis = axis });
        }

        void Update()
        {
            // les débris de la file détruits par le temps sont retirés
            while (debris.Count > 0 && debris.Peek() == null) debris.Dequeue();
            for (int i = falling.Count - 1; i >= 0; i--)
            {
                var f = falling[i];
                float before = f.age;
                f.age += Time.deltaTime;
                float Angle(float a) => Mathf.Min(86f, a * a * 42f);
                f.t.RotateAround(f.pivot, f.axis, Angle(f.age) - Angle(before));
                falling[i] = f;
                if (before < 1.43f && f.age >= 1.43f)
                {
                    var tip = f.pivot + f.t.up * 4f * f.t.localScale.y;
                    Dust(tip, new Color(.45f, .5f, .3f), 40, 2.5f);
                    Sfx.Play(Sfx.Sound.Leaves, 1f, .7f);
                }
                if (f.age > 2.6f)
                {
                    Destroy(f.t.gameObject);
                    falling.RemoveAt(i);
                }
            }
        }
    }
}

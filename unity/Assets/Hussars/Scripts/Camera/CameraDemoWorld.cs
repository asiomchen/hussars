#nullable enable
using UnityEngine;

namespace Hussars.Game.Cameras
{
    /// <summary>Test world for the camera: a checkered ground, coloured cubes, and tall pillars at the map corners.</summary>
    public sealed class CameraDemoWorld : MonoBehaviour
    {
        public float HalfSize = 200;

        private void Awake() => Build(HalfSize);

        public static GameObject Build(float half)
        {
            var root = new GameObject("Camera demo world");

            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            tex.SetPixels(new[] { new Color(0.32f, 0.5f, 0.28f), new Color(0.38f, 0.58f, 0.32f), new Color(0.38f, 0.58f, 0.32f), new Color(0.32f, 0.5f, 0.28f) });
            tex.Apply();
            var ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ground.name = "Ground";
            ground.transform.SetParent(root.transform);
            ground.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(90, 0, 0));
            ground.transform.localScale = new Vector3(half * 2, half * 2, 1);
            var gm = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            gm.SetTexture("_BaseMap", tex);
            gm.SetTextureScale("_BaseMap", new Vector2(half / 4, half / 4));
            ground.GetComponent<MeshRenderer>().sharedMaterial = gm;

            var rnd = new System.Random(7);
            var cubeShader = Shader.Find("Universal Render Pipeline/Unlit");
            for (var x = -half + 10; x < half; x += 20)
                for (var z = -half + 10; z < half; z += 20)
                {
                    var c = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    c.transform.SetParent(root.transform);
                    var h = 2 + (float)rnd.NextDouble() * 8;
                    c.transform.position = new Vector3(x + (float)rnd.NextDouble() * 6 - 3, h / 2, z + (float)rnd.NextDouble() * 6 - 3);
                    c.transform.localScale = new Vector3(3, h, 3);
                    c.transform.rotation = Quaternion.Euler(0, (float)rnd.NextDouble() * 90, 0);
                    var material = new Material(cubeShader);
                    material.SetColor("_BaseColor", Color.HSVToRGB((float)rnd.NextDouble(), 0.55f, 0.9f));
                    c.GetComponent<MeshRenderer>().sharedMaterial = material;
                }
            foreach (var sx in new[] { -1, 1 })
                foreach (var sz in new[] { -1, 1 })
                {
                    var p = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    p.transform.SetParent(root.transform);
                    p.name = "Corner pillar";
                    p.transform.position = new Vector3(sx * half, 15, sz * half);
                    p.transform.localScale = new Vector3(3, 30, 3);
                    var material = new Material(cubeShader);
                    material.SetColor("_BaseColor", Color.red);
                    p.GetComponent<MeshRenderer>().sharedMaterial = material;
                }
            return root;
        }
    }
}

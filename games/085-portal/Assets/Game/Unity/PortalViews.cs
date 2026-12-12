using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Game.Unity
{
    internal sealed class PortalViews : IDisposable
    {
        internal const int MaxDepth = 2;
        private static readonly int ColorId = Shader.PropertyToID("_PortalColor");
        private static readonly int ViewId = Shader.PropertyToID("_PortalView");
        private static readonly int OpenId = Shader.PropertyToID("_PortalOpen");
        private static readonly Color[] Colors = { new(0.13f, 0.66f, 1), new(1, 0.43f, 0.12f) };
        private readonly Camera main;
        private readonly Func<RenderTexture, bool> createTexture;
        private readonly Camera[] cameras = new Camera[MaxDepth];
        private readonly MeshRenderer[] surfaces = new MeshRenderer[2];
        private readonly Material[] materials = new Material[2];
        private readonly RenderTexture[,] textures = new RenderTexture[2, 3];
        private readonly Transform root;
        private readonly Plane[] frustum = new Plane[6];
        private readonly int width;
        private int height;
        private bool reportedFailure;

        public int Requests { get; private set; }
        public int Deepest { get; private set; }
        public bool DistinctRootImages =>
            materials[0].GetTexture(ViewId) is RenderTexture first &&
            materials[1].GetTexture(ViewId) is RenderTexture second && first != second;

        internal RenderTexture Image(int index) => materials[index].GetTexture(ViewId) as RenderTexture;
        internal bool IsVisible(int index) => surfaces[index].enabled;

        public PortalViews(Camera view, Shader shader, PortalSettings settings,
            Func<RenderTexture, bool> createTexture = null)
        {
            main = view;
            this.createTexture = createTexture ?? (texture => texture.Create());
            width = settings.TextureWidth;
            root = new GameObject("Portal views").transform;
            for (var i = 0; i < cameras.Length; i++)
            {
                var camera = new GameObject($"Portal camera {i + 1}").AddComponent<Camera>();
                camera.transform.SetParent(root);
                camera.enabled = false;
                camera.GetUniversalAdditionalCameraData().renderShadows = false;
                cameras[i] = camera;
            }

            for (var i = 0; i < surfaces.Length; i++)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = i == 0 ? "Blue aperture" : "Orange aperture";
                quad.transform.SetParent(root);
                quad.transform.localScale = new Vector3(settings.Aperture.x * 2, settings.Aperture.y * 2, 1);
                UnityEngine.Object.Destroy(quad.GetComponent<Collider>());
                materials[i] = new Material(shader);
                materials[i].SetColor(ColorId, Colors[i]);
                surfaces[i] = quad.GetComponent<MeshRenderer>();
                surfaces[i].sharedMaterial = materials[i];
            }
        }

        public void UpdatePortals(PlacedPortal?[] portals)
        {
            for (var i = 0; i < surfaces.Length; i++)
            {
                surfaces[i].enabled = portals[i].HasValue;
                if (portals[i].HasValue)
                {
                    var portal = portals[i].Value;
                    surfaces[i].transform.SetPositionAndRotation(portal.Center + portal.Normal * 0.006f, portal.Rotation);
                }

                SetImage(i, null);
            }
        }

        public void Render(PlacedPortal?[] portals)
        {
            Requests = Deepest = 0;
            if (!portals[0].HasValue || !portals[1].HasValue || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                return;
            }

            RenderTexture first = null;
            RenderTexture second = null;
            try
            {
                var requiredHeight = Mathf.Max(1, Mathf.RoundToInt(width / main.aspect));
                if (requiredHeight != height)
                {
                    ReleaseTextures();
                    height = requiredHeight;
                }

                first = Draw(main, portals, 0, 0, 1, -1);
                second = Draw(main, portals, 1, 1, 1, -1);
                reportedFailure = false;
            }
            catch (Exception error)
            {
                first = second = null;
                Requests = Deepest = 0;
                if (!reportedFailure)
                {
                    Debug.LogWarning($"ポータル描画を閉じました: {error.Message}");
                    reportedFailure = true;
                }
            }
            finally
            {
                surfaces[0].enabled = surfaces[1].enabled = true;
                SetImage(0, first);
                SetImage(1, second);
            }
        }

        private RenderTexture Draw(Camera observer, PlacedPortal?[] portals, int index, int branch, int depth, int excluded)
        {
            var entry = portals[index].Value;
            var exit = portals[1 - index].Value;
            if (index == excluded || !Visible(observer, entry, surfaces[index].bounds))
            {
                return null;
            }

            var camera = cameras[depth - 1];
            camera.CopyFrom(main);
            camera.enabled = false;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.aspect = main.aspect;
            var origin = observer.transform;
            camera.transform.SetPositionAndRotation(entry.MapPoint(exit, origin.position), entry.MapRotation(exit, origin.rotation));
            camera.ResetWorldToCameraMatrix();
            camera.ResetProjectionMatrix();
            var matrix = camera.worldToCameraMatrix;
            var normal = matrix.MultiplyVector(exit.Normal);
            var point = matrix.MultiplyPoint(exit.Center + exit.Normal * 0.014f);
            camera.projectionMatrix = camera.CalculateObliqueMatrix(new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, point)));

            // The exit opening is behind the clip plane. Only the other opening can recurse.
            var deeper = depth < MaxDepth ? Draw(camera, portals, index, branch, depth + 1, 1 - index) : null;
            surfaces[1 - index].enabled = false;
            surfaces[index].enabled = true;
            SetImage(index, deeper);
            var target = Target(branch, depth);
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            RenderPipeline.SubmitRenderRequest(camera, request);
            Requests++;
            Deepest = Mathf.Max(Deepest, depth);
            return target;
        }

        private bool Visible(Camera camera, PlacedPortal portal, Bounds bounds)
        {
            if (Vector3.Dot(camera.transform.position - portal.Center, portal.Normal) <= 0.01f)
            {
                return false;
            }

            GeometryUtility.CalculateFrustumPlanes(camera, frustum);
            return GeometryUtility.TestPlanesAABB(frustum, bounds);
        }

        private RenderTexture Target(int branch, int depth)
        {
            if (!textures[branch, depth])
            {
                var texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = $"Portal {branch + 1} depth {depth}",
                    antiAliasing = 1
                };
                if (!createTexture(texture))
                {
                    UnityEngine.Object.Destroy(texture);
                    throw new InvalidOperationException("ポータルの描画先を作成できませんでした。");
                }

                textures[branch, depth] = texture;
            }

            return textures[branch, depth];
        }

        private void SetImage(int index, RenderTexture texture)
        {
            materials[index].SetFloat(OpenId, texture ? 1 : 0);
            materials[index].SetTexture(ViewId, texture);
        }

        private void ReleaseTextures()
        {
            for (var branch = 0; branch < textures.GetLength(0); branch++)
            {
                for (var depth = 1; depth <= MaxDepth; depth++)
                {
                    var texture = textures[branch, depth];
                    if (texture)
                    {
                        texture.Release();
                        UnityEngine.Object.Destroy(texture);
                        textures[branch, depth] = null;
                    }
                }
            }
        }

        public void Dispose()
        {
            ReleaseTextures();
            foreach (var material in materials)
            {
                UnityEngine.Object.Destroy(material);
            }

            if (root)
            {
                UnityEngine.Object.Destroy(root.gameObject);
            }
        }
    }
}

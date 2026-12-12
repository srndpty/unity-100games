using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Game.Unity
{
    internal sealed class PhotoImages : IDisposable
    {
        private const int Width = 640;
        private const int Height = 360;
        private readonly Dictionary<int, Texture2D> images = new();

        public Texture2D this[int id] => images[id];

        public int Count => images.Count;
        public void Add(int id, Texture2D texture) => images.Add(id, texture);

        public void Remove(int id)
        {
            if (images.Remove(id, out var texture))
            {
                UnityEngine.Object.Destroy(texture);
            }
        }

        public static Texture2D Take(Camera view)
        {
            var destination = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var rect = view.rect;
            Texture2D image = null;
            try
            {
                view.rect = new Rect(0, 0, 1, 1);
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = destination };
                if (!RenderPipeline.SupportsRenderRequest(view, request))
                {
                    throw new InvalidOperationException("撮影用の描画要求を利用できません。");
                }

                RenderPipeline.SubmitRenderRequest(view, request);
                RenderTexture.active = destination;
                image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                image.Apply(false, false);
                var result = image;
                image = null;
                return result;
            }
            finally
            {
                if (image)
                {
                    UnityEngine.Object.Destroy(image);
                }

                view.rect = rect;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(destination);
            }
        }

        public void Dispose()
        {
            foreach (var image in images.Values)
            {
                UnityEngine.Object.Destroy(image);
            }

            images.Clear();
        }
    }
}

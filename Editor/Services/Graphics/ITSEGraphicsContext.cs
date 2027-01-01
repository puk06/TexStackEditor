#nullable enable
using System;
using net.puk06.TexStackEditor.Models;
using UnityEngine;

namespace net.puk06.TexStackEditor.Editor.Services.Graphics
{
    internal interface ITSEGraphicsSurface : IDisposable
    {
        int Width { get; }
        int Height { get; }
    }

    internal interface ITSEGraphicsContext : IDisposable
    {
        ITSEGraphicsSurface? CreateRenderTexture(int width, int height);
        ITSEGraphicsSurface? UploadTexture(Texture source);
        ITSEGraphicsSurface? Blend(ITSEGraphicsSurface baseTexture, ITSEGraphicsSurface layerTexture, LayerNodeConfiguration configuration);
        ITSEGraphicsSurface? Process(TSELayerNode node, ITSEGraphicsSurface sourceTexture);
        RenderTexture? Materialize(ITSEGraphicsSurface surface);
    }
}

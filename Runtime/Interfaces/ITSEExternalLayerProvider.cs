using UnityEngine;

namespace net.puk06.TexStackEditor.Interfaces
{
    public interface ITSEExternalLayerProvider
    {
        public RenderTexture GetExternalLayerTexture();
    }
}

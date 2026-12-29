using UnityEngine;

namespace net.puk06.TexStackEditor.Interfaces
{
    public interface ITSEExternalLayerProvider
    {
        /// <summary>
        /// 外部ツールで生成したレイヤーテクスチャを返します。
        /// 返された RenderTexture は TexStackEditor 側で処理した後に解放されます。
        /// </summary>
        public RenderTexture GetExternalLayerTexture();
    }
}

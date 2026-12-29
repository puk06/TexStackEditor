using UnityEngine;

namespace net.puk06.TexStackEditor.Interfaces
{
    public interface ITSEExternalLayerProvider
    {
        /// <summary>
        /// 外部ツールが生成するレイヤーテクスチャのサイズを返します。
        /// TexStackEditor はこのサイズで書き込み先の RenderTexture を生成します。
        /// </summary>
        public Vector2Int GetExternalLayerTextureSize();

        /// <summary>
        /// 外部ツールの出力を destination に書き込みます。
        /// destination は TexStackEditor が生成・所有し、処理後に破棄します。
        /// 実装側では破棄しないでください。
        /// </summary>
        /// <param name="destination">外部ツールの出力先。TexStackEditor が生成し、このメソッドの完了後に破棄します。</param>
        public void RenderExternalLayerTexture(RenderTexture destination);
    }
}

#nullable enable
using System;

namespace net.puk06.TexStackEditor.Editor.Services.Graphics
{
    /// <summary>
    /// 選択されたオプショナルなグラフィックスバックエンドが利用できない場合に投げる例外。
    /// これを捕捉した場合は内蔵バックエンドへフォールバックします。
    /// </summary>
    internal sealed class TSEGraphicsBackendUnavailableException : Exception
    {
        internal TSEGraphicsBackendUnavailableException(string message) : base(message)
        {
        }

        internal TSEGraphicsBackendUnavailableException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}

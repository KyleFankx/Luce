using System;
using System.Threading.Tasks;

namespace Luce
{
    partial class Viewer
    {
        Photo inspecting;
        string RawCommand { get { return Current.Inspection != null ? "查看机内预览" :
            inspecting == Current ? "正在解码…" : "解码原始 RAW"; } }

        async void InspectRaw()
        {
            var item = Current;
            if (item == null || busy || exiting || !RawPreview.Supports(item.FileName)) return;
            if (inspecting != null) { Notify("正在解码 " + inspecting.Name); return; }
            if (item.Data == null || item.Preview == null) { Notify("正在读取照片"); return; }
            Stop();
            if (item.Inspection != null) item.Inspection = null;
            else
            {
                if (item.Data.Sensor) { Notify("当前已是 RAW 解码图像"); return; }
                var colors = cache.Colors;
                inspecting = item;
                Notify("正在解码原始 RAW…");
                try
                {
                    var result = await Task.Run(() => RawDecoder.Load(item.FileName, 0, colors, true, true, null));
                    if (exiting || Current != item || colors != cache.Colors) return;
                    result.Data.Camera = item.Data.Camera;
                    result.Data.Lens = item.Data.Lens;
                    result.Data.Date = item.Data.Date;
                    result.Data.Exposure = item.Data.Exposure;
                    item.Inspection = result;
                }
                catch (Exception error)
                {
                    if (!exiting && item == Current) Notify("保留机内预览  ·  " + error.GetBaseException().Message);
                    return;
                }
                finally { inspecting = null; }
            }
            CancelScan();
            ResetZoomSession();
            Plan();
            RefreshImage();
            PaintStrip();
            Notify(item.Inspection == null ? "机内预览" : "RAW 解码    " + item.Data.W + " × " + item.Data.H);
        }
    }
}

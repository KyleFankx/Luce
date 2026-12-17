using System;
using System.Threading.Tasks;

namespace Luce
{
    partial class Viewer
    {
        Photo inspecting;
        string RawCommand
        {
            get
            {
                if (inspecting == Current) return "正在解码…";
                return Current.Data != null && Current.Data.Sensor ? "查看机内预览" : "解码原始 RAW";
            }
        }

        async void InspectRaw()
        {
            var item = Current;
            if (item == null || busy || exiting || !RawPreview.Supports(item.FileName)) return;
            if (inspecting != null) { Notify("正在解码 " + inspecting.Name); return; }
            if (item.Data == null || item.Original == null) { Notify("正在读取照片"); return; }
            Stop();
            if (item.Inspection != null) item.Inspection = null;
            else
            {
                bool embedded = item.Data.Sensor;
                var colors = cache.Colors;
                var bytes = cache.Buffered(item);
                inspecting = item;
                Notify(embedded ? "正在读取机内预览…" : "正在解码原始 RAW…");
                try
                {
                    var result = await Task.Run(() =>
                    {
                        var input = bytes ?? item.CameraBytes();
                        return embedded
                            ? Decoder.Load(item.FileName, 0, colors, embeddedOnly: true, thumbnail: true, measure: true,
                                bytes: input, camera: item.IsCamera)
                            : RawDecoder.Load(item.LocalPath, 0, colors, true, true, null, input);
                    });
                    if (exiting || Current != item || colors != cache.Colors) return;
                    result.Data.Camera = item.Data.Camera ?? result.Data.Camera;
                    result.Data.Lens = item.Data.Lens ?? result.Data.Lens;
                    result.Data.Date = item.Data.Date ?? result.Data.Date;
                    if (!string.IsNullOrEmpty(item.Data.Exposure)) result.Data.Exposure = item.Data.Exposure;
                    item.Inspection = result;
                }
                catch (Exception error)
                {
                    if (!exiting && item == Current) Notify((embedded ? "保留 RAW 解码" : "保留机内预览") + "  ·  " + error.GetBaseException().Message);
                    return;
                }
                finally { inspecting = null; }
            }
            CancelScan();
            StopZoom();
            Plan();
            RefreshImage();
            PaintStrip();
            Notify((item.Data.Sensor ? "RAW 解码    " : "机内预览    ") + item.Data.W + " × " + item.Data.H);
        }
    }
}

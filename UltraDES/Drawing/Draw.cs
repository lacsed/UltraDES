// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-28-2020
// ***********************************************************************

using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using Newtonsoft.Json;

namespace UltraDES
{
    /// <summary>
    /// Internal helper for rendering Graphviz DOT descriptions into a standalone HTML page and opening it in the
    /// default browser.
    /// </summary>
    internal static class Draw
    {
        /// <summary>
        /// Writes a standalone HTML page that renders the Graphviz DOT graph <paramref name="dot"/> using Viz.js
        /// (with buttons to download the rendered graph as SVG or PNG) and opens it with the operating system's
        /// default viewer.
        /// </summary>
        /// <param name="dot">The Graphviz DOT source code describing the graph to render.</param>
        /// <param name="name">
        /// Base file name (without extension) and HTML page title. Invalid filename characters are replaced with
        /// <c>'_'</c>, and <c>"||"</c> in the resulting path is replaced with <c>"-"</c>. Defaults to <c>"image"</c>.
        /// Must not be <c>null</c>.
        /// </param>
        /// <exception cref="System.ArgumentNullException">
        /// Thrown when <paramref name="name"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="IOException">
        /// Thrown if creating or writing the output <c>.html</c> file in the current working directory fails.
        /// </exception>
        /// <exception cref="System.UnauthorizedAccessException">
        /// Thrown if the process does not have permission to write the output file.
        /// </exception>
        /// <remarks>
        /// Writes <c>{name}.html</c> to the current working directory referencing Viz.js v1.8.0 from GitHub (so
        /// rendering in the browser requires network access), opens it in the default viewer, and blocks the
        /// calling thread for 1000 ms.
        /// </remarks>
        public static void ShowDotCode(string dot, string name = "image")
        {
            name = Path.GetInvalidFileNameChars().Aggregate(name, (current, c) => current.Replace(c, '_'));
            var path = $"{name}.html";
            path = path.Replace("||", "-");

            var source = $@"
<!DOCTYPE HTML>
<HTML>
<HEAD>
    <meta charset=""UTF-8"">
    <TITLE>{WebUtility.HtmlEncode(name)}</TITLE>
    <script src=""https://github.com/mdaines/viz.js/releases/download/v1.8.0/viz.js""></script>
</HEAD>
<BODY>
    <div style=""height: 50px; width: 100%;"">
        <button type=""button"" id=""saveSvg"">Save as SVG</button>
        <button type=""button"" id=""savePng"">Save as PNG</button>
    </div>
    <img id=""cluster"" alt=""Graph"">
    <script>
        const name = {ScriptString(name)};
        const dot = {ScriptString(dot)};
        const svg = Viz(dot, {{ format: 'svg', engine: 'dot', totalMemory: 1024*1024*1024 }});
        // Keep Graphviz output in an image context, outside the page's DOM.
        const url = URL.createObjectURL(new Blob([svg], {{type: 'image/svg+xml'}}));
        document.getElementById('cluster').src = url;

        function download(source, fileName) {{
            const a = document.createElement('a');
            a.href = source;
            a.download = fileName;
            a.click();
        }}

        document.getElementById('saveSvg').onclick = () => download(url, name + '.svg');
        document.getElementById('savePng').onclick = () => {{
            Viz.svgXmlToPngImageElement(svg, undefined, (err, img) => {{
                if (err) throw err;
                download(img.src, name + '.png');
            }});
        }};
    </script>
</BODY>
</HTML>
";
            using (var file = new StreamWriter(path))
            {
                file.WriteLine(source);
            }

            OpenFile(path);
            Thread.Sleep(1000);
        }

        // Escape '<' as well as JavaScript delimiters so even a closing script tag is data.
        private static string ScriptString(string value) =>
            JsonConvert.ToString(value ?? string.Empty, '"', StringEscapeHandling.EscapeHtml);

        internal static void OpenFile(string filePath)
        {
            // An absolute path cannot be mistaken for an option or a URI scheme.
            filePath = Path.GetFullPath(filePath);
            var startInfo = new ProcessStartInfo();
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                startInfo.FileName = filePath;
                startInfo.UseShellExecute = true;
            }
            else
            {
                startInfo.FileName = RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "open" : "xdg-open";
                startInfo.UseShellExecute = false;
                startInfo.ArgumentList.Add(filePath);
            }

            Process.Start(startInfo)?.Dispose();
        }
    }
}

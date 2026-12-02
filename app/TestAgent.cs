using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HtmlAppHost;

/// <summary>
/// The app's own test agent (MTD_AGENT=1). It loads the page the way the window does,
/// drives it through every mechanism and every export, and writes a report:
///   %LOCALAPPDATA%\MechDesigner\agent-report.txt   (human readable)
///   %LOCALAPPDATA%\MechDesigner\agent-steps\*.step (what the CAD kernel produced)
/// Nothing is sent anywhere and no dialog is shown.
/// </summary>
internal sealed class TestAgent : Form
{
    private readonly WebView2 _w = new() { Dock = DockStyle.Fill };
    private readonly List<string> _log = new();
    private readonly string _folder = AppPaths.Data;
    private readonly string _outDir;
    private int _pass, _fail;
    private string? _savedZip;

    public TestAgent()
    {
        _outDir = Path.Combine(_folder, "agent-steps");
        Size = new Size(1200, 800);
        Controls.Add(_w);
        Load += async (_, _) => await Run();
    }

    private void Say(string line) => _log.Add(line);

    private void Check(string what, bool ok, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        Say((ok ? "[PASS] " : "[FAIL] ") + what + (detail.Length > 0 ? " — " + detail : ""));
    }

    private async Task<string> Js(string script)
    {
        var r = await _w.CoreWebView2.ExecuteScriptAsync(script);
        if (r == null) return "";
        try { return System.Text.Json.JsonSerializer.Deserialize<string>(r) ?? ""; } catch { return r; }
    }

    private async Task Run()
    {
        Directory.CreateDirectory(_outDir);
        CadKernel.LoadSettings();
        Say("Mechanical Transmission Designer — test agent");
        Say("date: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        Say("kernel: " + CadKernel.Describe());
        Say("");

        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, _folder);
            await _w.EnsureCoreWebView2Async(env);
            var html = File.ReadAllText(MainForm.EnsurePageFile(), Encoding.UTF8);
            var core = _w.CoreWebView2;
            core.WebMessageReceived += (_, e) =>
            {
                var msg = e.TryGetWebMessageAsString() ?? "";
                if (msg.StartsWith("CADBUILD|", StringComparison.Ordinal))
                    Say("      window got: " + msg.Substring(0, Math.Min(60, msg.Length)));
                if (msg.StartsWith("CADBUILD|", StringComparison.Ordinal))
                {
                    var body = msg.Substring("CADBUILD|".Length);
                    var bar = body.IndexOf('|');
                    var id = bar > 0 ? body.Substring(0, bar) : "";
                    if (id.Length > 0 && id[0] == 'j')
                    {
                        Say("      job " + id + ": " + (body.Length > 400 ? body.Substring(0, 400) + "…" : body));
                        var job = body.Substring(bar + 1);
                    if (job.Contains("\"helix\"")) Say("      HELIX job " + id);
                        Task.Run(() =>
                        {
                            try
                            {
                                var res = CadKernel.Build(job, Path.Combine(_outDir, id), CancellationToken.None);
                                if (!res.Ok || res.StepPath == null)
                                {
                                    Say("      kernel failed " + id + ": " + (res.Error ?? "?") + (res.Report != null ? res.Report.ToJsonString().Substring(0, Math.Min(160, res.Report.ToJsonString().Length)) : ""));
                                    var fail = "CADERR|" + id + "|" + (res.Error ?? "failed");
                                    BeginInvoke(new Action(() => core.PostWebMessageAsString(fail)));
                                    return;
                                }
                                Say("      kernel built " + id + ": " + new FileInfo(res.StepPath).Length + " bytes " +
                                    (res.Report?["kinds"]?.ToJsonString() ?? ""));
                                File.Copy(res.StepPath, Path.Combine(_outDir, id + "_" + Path.GetFileName(res.StepPath)), true);
                                // v2 hand-over: the page fetches the file the kernel wrote (no base64 message)
                                var rel = Path.GetRelativePath(_folder, res.StepPath).Replace(Path.DirectorySeparatorChar, '/');
                                var reply = "CADOK|" + id + "|file:" + string.Join("/", rel.Split('/').Select(Uri.EscapeDataString));
                                BeginInvoke(new Action(() => core.PostWebMessageAsString(reply)));
                            }
                            catch (Exception ex)
                            {
                                var fail = "CADERR|" + id + "|" + ex.Message;
                                try { BeginInvoke(new Action(() => core.PostWebMessageAsString(fail))); } catch { }
                            }
                        });
                    }
                }
            };
            core.DownloadStarting += (_, e) =>
            {
                var name = Path.GetFileName(e.ResultFilePath);
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) _savedZip = name;
            };
            core.SetVirtualHostNameToFolderMapping("app.local", _folder, CoreWebView2HostResourceAccessKind.Allow);
            core.Navigate("https://app.local/" + Path.GetFileName(MainForm.EnsurePageFile()));
            for (var i = 0; i < 60; i++)
            {
                await Task.Delay(500);
                var ready = await Js("(typeof Journey!=='undefined'&&!!window.MTD_STEP)?'1':'0'");
                if (ready == "1") break;
            }

            // ---- 1. what the page sees -------------------------------------------
            Say("== page ==");
            var state = await Js("JSON.stringify({step:typeof window.MTD_STEP,cad:typeof window.MTD_CADKERNEL," +
                "gear:typeof window.MTD_CADGEAR,journey:typeof Journey,P:typeof window.__mtdP})");
            Say("objects: " + state);
            Check("page loaded with its modules", state.Contains("\"step\":\"object\"") && state.Contains("\"journey\":\"object\""), state);
            Check("CAD kernel bridge present", state.Contains("\"cad\":\"object\""), state);
            Check("part factory exposed", state.Contains("\"P\":\"function\""), state);

            // ---- 2. every mechanism: build it, look for errors -------------------
            Say("");
            Say("== mechanisms ==");
            var mechs = new[] { "spur", "helical", "bevel", "worm", "compound", "planetary", "cycloidal", "harmonic" };
            foreach (var mech in mechs)
            {
                var built = await Js(
                    "(function(){try{const J=window.Journey;J.viewMech='" + mech + "';J.asm=J.build('" + mech + "',true);" +
                    "return J.asm?'built':'null';}catch(e){return 'ERR '+e.message;}})()");
                await Task.Delay(400);
                var asm = await Js("(function(){try{const J=window.Journey;" +
                    "const p=(J.asm&&J.asm.parts)||[];const pp=J.printParts?J.printParts():[];" +
                    "return JSON.stringify({parts:p.length,printed:pp.length," +
                    "wormPrinted:pp.filter(x=>/Worm/.test(x.name)).length});}catch(e){return 'ERR '+e.message;}})()");
                Check("mechanism " + mech + " builds", built == "built" && asm.Contains("\"parts\""), built + " " + asm);
                Say("      " + asm);
                if (mech == "worm") Check("worm appears in the printed parts list", !asm.Contains("\"wormPrinted\":0"), asm);

                // every toothed part through the kernel, in its own frame (v2: gears by parameters)
                await Js("window.__agentParts='';(async function(){const out=[];try{const J=window.Journey,K=window.MTD_CADKERNEL;" +
                    "for(const p of J.partsAll().filter(x=>x.toothed)){const j=K.job('part',p,J);if(!j){out.push(p.name+': NO SPEC');continue;}" +
                    "const sp=j.parts[0],k=sp.kind+((sp.layers||[]).some(L=>L.outer&&/^g/.test(L.outer.k))?'+involute':'');" +
                    "try{const s=await K.build(j);out.push(p.name+': '+k+' '+s.length+' bytes');}catch(e){out.push(p.name+': '+k+' ERR '+e.message);}}" +
                    "}catch(e){out.push('ERR '+e.message);}window.__agentParts=JSON.stringify(out);})();'1'");
                var partsOut = "";
                for (var i = 0; i < 1200 && partsOut.Length == 0; i++) { await Task.Delay(500); partsOut = await Js("window.__agentParts||''"); }
                Say("      toothed parts: " + partsOut);
                Check("toothed parts of " + mech + " export through the kernel",
                    partsOut.Length > 2 && !partsOut.Contains("ERR") && !partsOut.Contains("NO SPEC"), partsOut);
                if (mech == "worm")
                    Check("the worm reaches the kernel as a worm (not a gear outline)", partsOut.Contains("Worm · ") && System.Text.RegularExpressions.Regex.IsMatch(partsOut, "Worm · [^\"]*: worm "), partsOut);
                if (mech == "bevel")
                    Check("both bevel gears reach the kernel as true bevel gears (kind bevel)",
                        System.Text.RegularExpressions.Regex.Matches(partsOut, "Bevel gear [12] · [^\"]*: bevel \\d+ bytes").Count == 2, partsOut);
            }

            // ---- 3. STEP for the assembly, through the kernel --------------------
            Say("");
            Say("== STEP from the CAD kernel ==");
            await Js("(function(){try{const J=window.Journey;J.viewMech='spur';J.asm=J.build('spur',true);}catch(e){}return '1';})()");
            await Task.Delay(1500);
            await Js("window.__agentStep='';(async function(){try{const K=window.MTD_CADKERNEL;const j=K.job('assembly',null,window.Journey);" +
                "const s=await K.build(j);window.__agentStep=(s.length>2000?'ok '+s.length+' bytes':'short '+s.length);}catch(e){window.__agentStep='ERR '+e.message;}})();'1'");
            var stepOk = "";
            for (var i = 0; i < 240 && stepOk.Length == 0; i++) { await Task.Delay(500); stepOk = await Js("window.__agentStep||''"); }
            Check("assembly STEP built through the page", stepOk.StartsWith("ok"), stepOk);

            // ---- 4. the export pack holds STEP files -----------------------------
            Say("");
            Say("== export pack ==");
            var probe = await Js("window.__probe='';(async function(){const out=[];try{" +
                "const K=window.MTD_CADKERNEL;out.push('K='+typeof K);" +
                "const parts=Journey.partsAll();out.push('parts='+parts.length);" +
                "const j=K.job('part',parts[0],Journey);out.push('job='+(j?j.what:'null'));" +
                "if(!j){out.push('null job');}else{out.push('start');window.__probe=out.join(' ; ');const s=await K.build(j);out.push('built '+s.length);}" +
                "}catch(e){out.push('ERR '+e.message+' @ '+(e.stack||'').split('\\n')[1]);}window.__probe=out.join(' ; ');})();'1'");
            for (var i = 0; i < 60; i++) { await Task.Delay(500); probe = await Js("window.__probe||''"); if (probe.Length > 0) break; }
            for (var i = 0; i < 400 && !probe.Contains("built ") && !probe.Contains("ERR"); i++) { await Task.Delay(500); probe = await Js("window.__probe||''"); }
            Say("      kernel probe: " + probe);
            var t0 = await Js("(function(){const t=[];try{t.push('sl='+Exporter.slug());}catch(e){t.push('slug ERR '+e.message);}" +
                "try{t.push('pp='+Journey.printParts().length);}catch(e){t.push('pp ERR '+e.message);}" +
                "try{t.push('stl='+(Exporter.partSTL(Journey.printParts()[0]).length));}catch(e){t.push('stl ERR '+e.message);}" +
                "try{t.push('z='+zipStore([{name:'a.txt',data:'hi'}]).length);}catch(e){t.push('zip ERR '+e.message);}" +
                "try{t.push('dl='+typeof downloadBytes);}catch(e){t.push('dl ERR '+e.message);}return t.join(' ; ');})()");
            Say("      steps: " + t0);
            var pack = await Js(
                "window.__agentPack='';(async function(){try{const f=await Exporter.zipAll();" +
                "const step=f.filter(n=>/^STEP\\//.test(n));window.__agentPack=JSON.stringify({files:f.length,step:step.length,first:step[0]||''});}" +
                "catch(e){window.__agentPack='ERR '+(e&&e.stack?e.stack.split('\\n').slice(0,4).join(' | '):e.message);}})();'1'");
            var isFn = await Js("(typeof Exporter==='object'&&typeof Exporter.zipAll==='function')?'yes':('no:'+typeof Exporter)");
            Say("      Exporter.zipAll: " + isFn);
            var packOk = "";
            // the pack builds every part through the kernel one by one (~5 s each on a laptop): allow 10 min
            for (var i = 0; i < 1200 && packOk.Length == 0; i++) { await Task.Delay(500); packOk = await Js("window.__agentPack||''"); }
            for (var i = 0; i < 20 && _savedZip == null; i++) await Task.Delay(500);
            Check("download pack contains STEP files", packOk.Contains("\"step\":") && !packOk.Contains("\"step\":0"), packOk);
            Say("      " + packOk);
            var dl = await Js("(function(){const t=(window.__agentDl||[]).slice(-6);return JSON.stringify(t);})()");
            Say("      downloads the page started: " + dl);
            var errs = await Js("JSON.stringify((window.MTD_LOG||[]).slice(-8))");
            Say("      page log: " + errs);
            Check("zip download reached the window", _savedZip != null, _savedZip ?? "no DownloadStarting for the pack");

            // ---- 5. the page's own validation suite ------------------------------
            Say("");
            Say("== page self-tests ==");
            var val = await Js("(function(){try{const r=window.runValidation();return JSON.stringify({total:r.length,ok:r.filter(x=>x.ok).length," +
                "bad:r.filter(x=>!x.ok).map(x=>x.name).slice(0,6)});}catch(e){return 'ERR '+e.message;}})()");
            Check("page validation suite runs", val.Contains("\"total\""), val);
            Say("      " + val);

            // ---- 6. what the kernel wrote ----------------------------------------
            Say("");
            Say("== kernel output ==");
            var steps = Directory.Exists(_outDir) ? Directory.GetFiles(_outDir, "*.step") : Array.Empty<string>();
            foreach (var f in steps) Say("  " + Path.GetFileName(f) + "  " + new FileInfo(f).Length + " bytes");
            Check("kernel wrote STEP files", steps.Length > 0, steps.Length + " files");

            // ---- 7. import every STEP back: solids, volume, face types ----------
            Say("");
            Say("== STEP import check (cq/check_step.py) ==");
            var chk = await Task.Run(() => CadKernel.RunTool("check_step.py", new[] { _outDir }));
            var invalid = 0;
            foreach (var line in chk.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                Say("  " + line.Trim());
                if (line.Contains("\"valid\": false") || line.Contains("\"solids\": 0")) invalid++;
            }
            Check("every STEP imports back as valid solids", chk.Trim().Length > 0 && invalid == 0, invalid + " bad file(s)");
        }
        catch (Exception ex)
        {
            Check("agent ran without throwing", false, ex.Message);
        }

        Say("");
        Say($"RESULT: {_pass} passed, {_fail} failed");
        File.WriteAllLines(Path.Combine(_folder, "agent-report.txt"), _log);
        Close();
    }
}

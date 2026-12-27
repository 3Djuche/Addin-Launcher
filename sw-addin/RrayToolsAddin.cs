using Microsoft.Win32;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: ComVisible(false)]
[assembly: AssemblyTitle("Rray Tools")]
[assembly: AssemblyVersion("0.1.0.0")]

namespace RrayTools
{
    /// <summary>
    /// Single SolidWorks UI host add-in that owns the shared "Rray Tools" CommandManager tab
    /// (cleanly sectioned) and the shared "Tools > Rray Tools" submenu, dispatching clicks to
    /// whichever Rray Tools add-ins are installed and loaded.
    /// </summary>
    [ComVisible(true)]
    [Guid(AddinId)]
    [ProgId("RrayTools.Addin")]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public sealed class SwAddin : ISwAddin
    {
        public const string AddinId = "7D4C8E32-4B9A-4D21-9E5F-2A7C1E6B8F41";
        private const int CommandGroupId = 681202;
        private const string TabName = "RRay Tools";

        private const string FftGuid = "{00E5E9CC-820C-4391-AF06-C34E50728BCB}";
        private const string AutoBomGuid = "{E134806A-6834-451B-80E5-94CFA4967D88}";
        private const string AutoCutListGuid = "{B0B116CE-FAD5-4B33-9DB0-E1ED77E98884}";
        private const string AutoExportGuid = "{1E64973B-2FDF-42A5-9976-1B3E2C715FC4}";
        private const string DrawingEditorGuid = "{788F8B9D-DA8C-4E0E-A32E-2D132021818A}";

        private static readonly int[] IconSizes = { 20, 32, 40, 64, 96, 128 };
        private static readonly string[] IconResources =
        {
            "RrayTools.fast-feature-tree.png",
            "RrayTools.auto-bom.png",
            "RrayTools.auto-cut-list.png",
            "RrayTools.auto-export.png",
            "RrayTools.drawing-editor.png",
            "RrayTools.launcher.png"
        };

        private ISldWorks swApp;
        private ICommandManager commands;
        private int addinCookie;

        private int cmdFft;
        private int cmdFftWorkspace;
        private int cmdFftCheckOut;
        private int cmdFftCheckIn;
        private int cmdFftCancelCheckout;
        private int cmdFftWriteVault;
        private int cmdFftRefUpdates;
        private int cmdFftRunExports;
        private int cmdAutoBom;
        private int cmdAutoCutList;
        private int cmdAutoExport;
        private int cmdDrawingEditor;

        [ComRegisterFunction]
        public static void Register(Type type)
        {
            using (var key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\SOLIDWORKS\AddIns\{" + AddinId + "}"))
            {
                key.SetValue("", 0, RegistryValueKind.DWord);
                key.SetValue("Title", "RRay Tools");
                key.SetValue("Description", "Unified RRay Tools tab and Tools menu for SolidWorks add-ins.");
                string icon = EnsureSingleIcon16();
                if (!string.IsNullOrEmpty(icon) && File.Exists(icon))
                    key.SetValue("Icon Path", icon);
            }
            using (var key = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\SolidWorks\AddInsStartup\{" + AddinId + "}"))
            {
                key.SetValue("", 1, RegistryValueKind.DWord);
            }
        }

        [ComUnregisterFunction]
        public static void Unregister(Type type)
        {
            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\SOLIDWORKS\AddIns\{" + AddinId + "}", false);
            Registry.CurrentUser.DeleteSubKeyTree(@"SOFTWARE\SolidWorks\AddInsStartup\{" + AddinId + "}", false);
        }

        public bool ConnectToSW(object thisSw, int cookie)
        {
            swApp = (ISldWorks)thisSw;
            addinCookie = cookie;
            try
            {
                if (!swApp.SetAddinCallbackInfo2(0, this, cookie))
                    throw new InvalidOperationException("SolidWorks could not register Rray Tools callbacks.");

                commands = swApp.GetCommandManager(cookie);
                BuildCommandsAndTabs();
                return true;
            }
            catch (Exception error)
            {
                Log("ConnectToSW failed: " + error);
                DisconnectFromSW();
                return false;
            }
        }

        public bool DisconnectFromSW()
        {
            if (commands != null)
            {
                try { commands.RemoveCommandGroup2(CommandGroupId, true); } catch { }
                try { Marshal.ReleaseComObject(commands); } catch { }
                commands = null;
            }
            if (swApp != null)
            {
                try { Marshal.ReleaseComObject(swApp); } catch { }
                swApp = null;
            }
            return true;
        }

        private void BuildCommandsAndTabs()
        {
            bool hasFft = IsAddinInstalled(FftGuid);
            bool hasBom = IsAddinInstalled(AutoBomGuid);
            bool hasCutList = IsAddinInstalled(AutoCutListGuid);
            bool hasExport = IsAddinInstalled(AutoExportGuid);
            bool hasDrawing = IsAddinInstalled(DrawingEditorGuid);

            Log(string.Format("BuildCommandsAndTabs: PDM={0} BOM={1} CutList={2} Export={3} Drawing={4}", hasFft, hasBom, hasCutList, hasExport, hasDrawing));

            if (!hasFft && !hasBom && !hasCutList && !hasExport && !hasDrawing)
                return;

            // Remove any prior cached command groups so SolidWorks always builds the full menu & tab fresh.
            foreach (int oldId in new[] { 681200, 681201, CommandGroupId })
            {
                try { commands.RemoveCommandGroup2(oldId, true); } catch { }
            }

            int errors = 0;
            // HasMenu = true creates "Tools > RRay Tools >" with an arrow automatically.
            var group = commands.CreateCommandGroup2(
                CommandGroupId,
                TabName,
                "RRay Tools",
                "RRay Tools for SolidWorks",
                -1,
                true,
                ref errors);
            if (group == null)
                throw new InvalidOperationException("Could not create RRay Tools command group: " + errors);

            string[] strips = EnsureIconStrips();
            if (strips != null && strips.Length > 0)
            {
                group.IconList = strips;
                group.MainIconList = strips;
            }

            group.HasMenu = true;
            group.HasToolbar = true;
            group.ShowInDocumentType =
                (int)swDocumentTypes_e.swDocPART
                | (int)swDocumentTypes_e.swDocASSEMBLY
                | (int)swDocumentTypes_e.swDocDRAWING;

            int itemType = (int)(swCommandItemType_e.swMenuItem | swCommandItemType_e.swToolbarItem);
            int idxFft = -1, idxBom = -1, idxCutList = -1, idxExport = -1, idxDrawing = -1;
            int idxWorkspace = -1, idxCheckOut = -1, idxCheckIn = -1, idxCancelCheckout = -1;
            int idxWriteVault = -1, idxRefUpdates = -1, idxRunExports = -1;

            // Main tools
            if (hasFft)
                idxFft = group.AddCommandItem2("PDM", -1, "Open PDM", "PDM", 0, "RunFft", "EnableFft", 1, itemType);
            if (hasBom)
                idxBom = group.AddCommandItem2("BOM", -1, "Open BOM", "BOM", 1, "RunAutoBom", "EnableAutoBom", 2, itemType);
            if (hasCutList)
                idxCutList = group.AddCommandItem2("CutList", -1, "Label cut-list items", "CutList", 2, "RunAutoCutList", "EnableAutoCutList", 3, itemType);
            if (hasExport)
                idxExport = group.AddCommandItem2("Export", -1, "Export STEP files and flat patterns", "Export", 3, "RunAutoExport", "EnableAutoExport", 4, itemType);
            if (hasDrawing)
                idxDrawing = group.AddCommandItem2("Drawing", -1, "Open Drawing", "Drawing", 4, "RunDrawingEditor", "EnableDrawingEditor", 5, itemType);

            // FastFeatureTree vault & workspace commands (separated in menu with a spacer)
            if (hasFft)
            {
                group.AddSpacer2(-1, (int)swCommandItemType_e.swMenuItem);
                idxWorkspace = group.AddCommandItem2("Workspace Setup", -1, "Configure managed workspace", "Workspace Setup", 0, "RunFftWorkspace", "EnableFftWorkspace", 10, itemType);
                idxCheckOut = group.AddCommandItem2("Check Out for Editing", -1, "Check out the active vault file", "Check Out for Editing", 0, "RunFftCheckOut", "EnableFftCheckOut", 11, itemType);
                idxCheckIn = group.AddCommandItem2("Check In", -1, "Check in the active vault file", "Check In", 0, "RunFftCheckIn", "EnableFftCheckIn", 12, itemType);
                idxCancelCheckout = group.AddCommandItem2("Cancel Checkout", -1, "Cancel checkout of the active vault file", "Cancel Checkout", 0, "RunFftCancelCheckout", "EnableFftCancelCheckout", 13, itemType);
                idxWriteVault = group.AddCommandItem2("Write Vault Values", -1, "Write pending vault values to the active file", "Write Vault Values", 0, "RunFftWriteVault", "EnableFftWriteVault", 14, itemType);
                idxRefUpdates = group.AddCommandItem2("Reference Updates", -1, "Repoint renamed or moved vault references", "Reference Updates", 0, "RunFftRefUpdates", "EnableFftRefUpdates", 15, itemType);
                idxRunExports = group.AddCommandItem2("Run Exports", -1, "Run pending vault exports", "Run Exports", 0, "RunFftRunExports", "EnableFftRunExports", 16, itemType);
            }

            if (!group.Activate())
                throw new InvalidOperationException("Could not activate Rray Tools command group.");

            cmdFft = idxFft >= 0 ? group.get_CommandID(idxFft) : 0;
            cmdAutoBom = idxBom >= 0 ? group.get_CommandID(idxBom) : 0;
            cmdAutoCutList = idxCutList >= 0 ? group.get_CommandID(idxCutList) : 0;
            cmdAutoExport = idxExport >= 0 ? group.get_CommandID(idxExport) : 0;
            cmdDrawingEditor = idxDrawing >= 0 ? group.get_CommandID(idxDrawing) : 0;
            cmdFftWorkspace = idxWorkspace >= 0 ? group.get_CommandID(idxWorkspace) : 0;
            cmdFftCheckOut = idxCheckOut >= 0 ? group.get_CommandID(idxCheckOut) : 0;
            cmdFftCheckIn = idxCheckIn >= 0 ? group.get_CommandID(idxCheckIn) : 0;
            cmdFftCancelCheckout = idxCancelCheckout >= 0 ? group.get_CommandID(idxCancelCheckout) : 0;
            cmdFftWriteVault = idxWriteVault >= 0 ? group.get_CommandID(idxWriteVault) : 0;
            cmdFftRefUpdates = idxRefUpdates >= 0 ? group.get_CommandID(idxRefUpdates) : 0;
            cmdFftRunExports = idxRunExports >= 0 ? group.get_CommandID(idxRunExports) : 0;

            int[] vaultSection = NonZero(cmdFftWorkspace, cmdFftCheckOut, cmdFftCheckIn, cmdFftCancelCheckout, cmdFftWriteVault, cmdFftRefUpdates, cmdFftRunExports);

            // Sectioned CommandManager tab per document type
            RebuildTab((int)swDocumentTypes_e.swDocPART,
                NonZero(cmdFft),
                NonZero(cmdAutoCutList, cmdAutoExport),
                vaultSection);

            RebuildTab((int)swDocumentTypes_e.swDocASSEMBLY,
                NonZero(cmdFft),
                NonZero(cmdAutoBom, cmdAutoExport),
                vaultSection);

            RebuildTab((int)swDocumentTypes_e.swDocDRAWING,
                NonZero(cmdFft),
                NonZero(cmdDrawingEditor),
                vaultSection);
        }

        private void RebuildTab(int documentType, params int[][] sections)
        {
            var nonEmpty = sections.Where(s => s != null && s.Length > 0).ToArray();
            if (nonEmpty.Length == 0) return;

            // Remove any existing "Rray Tools" / "RRay Tools" tabs owned by this host so sections stay clean and never duplicate.
            var existingTabs = commands.CommandTabs(documentType) as object[];
            if (existingTabs != null)
            {
                foreach (object tabObj in existingTabs)
                {
                    var existing = tabObj as CommandTab;
                    if (existing != null &&
                        (string.Equals(existing.Name, TabName, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(existing.Name, "Rray Tools", StringComparison.OrdinalIgnoreCase)))
                    {
                        try { commands.RemoveCommandTab(existing); } catch { }
                    }
                }
            }

            var tab = commands.AddCommandTab(documentType, TabName);
            if (tab == null) return;

            foreach (int[] section in nonEmpty)
            {
                var box = tab.AddCommandTabBox();
                int[] display = section.Select(id => (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow).ToArray();
                box.AddCommands(section, display);
            }
        }

        private static int[] NonZero(params int[] ids)
        {
            return ids.Where(id => id != 0).ToArray();
        }

        // Dispatch helpers

        private object GetAddin(string guid)
        {
            if (swApp == null) return null;
            try { return swApp.GetAddInObject(guid); }
            catch { return null; }
        }

        private object GetOrLoadAddin(string guid)
        {
            object target = GetAddin(guid);
            if (target != null) return target;
            string dllPath = GetAddinDllPath(guid);
            if (!string.IsNullOrEmpty(dllPath) && File.Exists(dllPath))
            {
                try
                {
                    swApp.LoadAddIn(dllPath);
                    target = GetAddin(guid);
                }
                catch (Exception ex)
                {
                    Log("LoadAddIn(" + dllPath + ") failed: " + ex.Message);
                }
            }
            return target;
        }

        private void Invoke(string guid, string toolName, string method)
        {
            try
            {
                object target = GetOrLoadAddin(guid);
                if (target == null)
                {
                    MessageBox.Show(
                        toolName + " is not currently enabled in SolidWorks. Enable it in Tools > Add-Ins.",
                        "RRay Tools",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
                target.GetType().InvokeMember(method, BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance, null, target, null);
            }
            catch (TargetInvocationException ex)
            {
                Log(toolName + "." + method + " failed: " + ex.InnerException);
                MessageBox.Show(ex.InnerException != null ? ex.InnerException.Message : ex.Message, toolName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                Log(toolName + "." + method + " failed: " + ex);
                MessageBox.Show(ex.Message, toolName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private int QueryEnable(string guid, string method)
        {
            try
            {
                object target = GetAddin(guid);
                if (target == null) return 0;
                object result = target.GetType().InvokeMember(method, BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance, null, target, null);
                return result is int ? (int)result : 1;
            }
            catch
            {
                return 0;
            }
        }

        private int QueryLaunchEnable(string guid, string method)
        {
            object target = GetAddin(guid);
            if (target == null) return IsAddinInstalled(guid) ? 1 : 0;
            return QueryEnable(guid, method);
        }

        // Public SolidWorks callbacks

        public void RunFft() { Invoke(FftGuid, "PDM", "ShowFastFeatureTree"); }
        public int EnableFft() { return QueryLaunchEnable(FftGuid, "EnableFastFeatureTree"); }

        public void RunFftWorkspace() { Invoke(FftGuid, "PDM", "ShowWorkspaceSetup"); }
        public int EnableFftWorkspace() { return QueryEnable(FftGuid, "EnableWorkspaceSetup"); }

        public void RunFftCheckOut() { Invoke(FftGuid, "PDM", "CheckOutActiveDocument"); }
        public int EnableFftCheckOut() { return QueryEnable(FftGuid, "EnableCheckOutActiveDocument"); }

        public void RunFftCheckIn() { Invoke(FftGuid, "PDM", "CheckInActiveDocument"); }
        public int EnableFftCheckIn() { return QueryEnable(FftGuid, "EnableCheckInActiveDocument"); }

        public void RunFftCancelCheckout() { Invoke(FftGuid, "PDM", "CancelCheckoutActiveDocument"); }
        public int EnableFftCancelCheckout() { return QueryEnable(FftGuid, "EnableCancelCheckoutActiveDocument"); }

        public void RunFftWriteVault() { Invoke(FftGuid, "PDM", "WriteVaultValuesActiveDocument"); }
        public int EnableFftWriteVault() { return QueryEnable(FftGuid, "EnableWriteVaultValuesActiveDocument"); }

        public void RunFftRefUpdates() { Invoke(FftGuid, "PDM", "MakeReferenceUpdates"); }
        public int EnableFftRefUpdates() { return QueryEnable(FftGuid, "EnableMakeReferenceUpdates"); }

        public void RunFftRunExports() { Invoke(FftGuid, "PDM", "RunExports"); }
        public int EnableFftRunExports() { return QueryEnable(FftGuid, "EnableRunExports"); }

        public void RunAutoBom() { Invoke(AutoBomGuid, "BOM", "ShowAutoBom"); }
        public int EnableAutoBom() { return QueryLaunchEnable(AutoBomGuid, "EnableAutoBom"); }

        public void RunAutoCutList() { Invoke(AutoCutListGuid, "CutList", "LabelCutList"); }
        public int EnableAutoCutList() { return QueryLaunchEnable(AutoCutListGuid, "CanLabel"); }

        public void RunAutoExport() { Invoke(AutoExportGuid, "Export", "OpenExport"); }
        public int EnableAutoExport() { return QueryLaunchEnable(AutoExportGuid, "CanOpen"); }

        public void RunDrawingEditor() { Invoke(DrawingEditorGuid, "Drawing", "ShowDrawingEditor"); }
        public int EnableDrawingEditor() { return QueryLaunchEnable(DrawingEditorGuid, "EnableDrawingEditor"); }

        // Installation detection & icon strip generation

        private static string GetAddinDllPath(string guid)
        {
            try
            {
                using (var clsidKey = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + guid + @"\InprocServer32"))
                {
                    if (clsidKey == null) return null;
                    var codeBase = clsidKey.GetValue("CodeBase") as string;
                    if (string.IsNullOrEmpty(codeBase)) return null;
                    return codeBase.StartsWith("file:///", StringComparison.OrdinalIgnoreCase)
                        ? codeBase.Substring(8).Replace("%20", " ").Replace('/', '\\')
                        : codeBase;
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool IsAddinInstalled(string guid)
        {
            try
            {
                using (var addinKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\SolidWorks\AddIns\" + guid))
                {
                    if (addinKey == null) return false;
                }
                string path = GetAddinDllPath(guid);
                return !string.IsNullOrEmpty(path) && File.Exists(path);
            }
            catch
            {
                return false;
            }
        }

        private static string[] EnsureIconStrips()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "RrayTools", "Icons");
                Directory.CreateDirectory(dir);
                var assembly = typeof(SwAddin).Assembly;
                var sources = new List<Image>();
                try
                {
                    foreach (string name in IconResources)
                    {
                        using (var stream = assembly.GetManifestResourceStream(name))
                        {
                            sources.Add(stream != null ? Image.FromStream(stream) : new Bitmap(32, 32));
                        }
                    }

                    var paths = new string[IconSizes.Length];
                    for (int s = 0; s < IconSizes.Length; s++)
                    {
                        int size = IconSizes[s];
                        string path = Path.Combine(dir, "rray-tools_" + size + ".png");
                        using (var strip = new Bitmap(size * sources.Count, size, PixelFormat.Format32bppArgb))
                        using (var g = Graphics.FromImage(strip))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.Clear(Color.Transparent);
                            for (int i = 0; i < sources.Count; i++)
                            {
                                g.DrawImage(sources[i], new Rectangle(i * size, 0, size, size));
                            }
                            strip.Save(path, ImageFormat.Png);
                        }
                        paths[s] = path;
                    }
                    return paths;
                }
                finally
                {
                    foreach (var img in sources) img.Dispose();
                }
            }
            catch (Exception ex)
            {
                Log("Icon strip generation failed: " + ex);
                return null;
            }
        }

        private static string EnsureSingleIcon16()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "RrayTools", "Icons");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "rray-tools_16.png");
                using (var stream = typeof(SwAddin).Assembly.GetManifestResourceStream("RrayTools.launcher.png"))
                {
                    if (stream == null) return null;
                    using (var src = Image.FromStream(stream))
                    using (var bmp = new Bitmap(16, 16, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.Clear(Color.Transparent);
                        g.DrawImage(src, new Rectangle(0, 0, 16, 16));
                        bmp.Save(path, ImageFormat.Png);
                    }
                }
                return path;
            }
            catch
            {
                return null;
            }
        }

        private static void Log(string message)
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "RrayTools");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "addin.log"), DateTime.Now.ToString("s") + " " + message + System.Environment.NewLine);
            }
            catch { }
        }
    }
}

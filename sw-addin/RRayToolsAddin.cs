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
[assembly: AssemblyTitle("RRay Tools")]
[assembly: AssemblyVersion("0.1.0.0")]

namespace RRay.Tools
{
    /// <summary>
    /// Single SolidWorks UI host add-in that owns the shared "RRay Tools" CommandManager tab
    /// (cleanly sectioned) and the shared "Tools > RRay Tools" submenu, dispatching clicks to
    /// whichever RRay Tools add-ins are installed and loaded.
    /// </summary>
    [ComVisible(true)]
    [Guid(AddinId)]
    [ProgId("RRay.Tools.Addin")]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public sealed class SwAddin : ISwAddin
    {
        public const string AddinId = "7D4C8E32-4B9A-4D21-9E5F-2A7C1E6B8F41";
        private const int CommandGroupId = 681206;
        private const string TabName = "RRay Tools";

        private const string PdmGuid = "{00E5E9CC-820C-4391-AF06-C34E50728BCB}";
        private const string BomGuid = "{E134806A-6834-451B-80E5-94CFA4967D88}";
        private const string CutListGuid = "{B0B116CE-FAD5-4B33-9DB0-E1ED77E98884}";
        private const string ExportGuid = "{1E64973B-2FDF-42A5-9976-1B3E2C715FC4}";
        private const string DrawingGuid = "{788F8B9D-DA8C-4E0E-A32E-2D132021818A}";

        private static readonly int[] IconSizes = { 20, 32, 40, 64, 96, 128 };
        private static readonly string[] IconResources =
        {
            "RRay.Tools.pdm.png",
            "RRay.Tools.bom.png",
            "RRay.Tools.cutlist.png",
            "RRay.Tools.export.png",
            "RRay.Tools.drawing.png",
            "RRay.Tools.launcher.png"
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
            bool hasPdm = IsAddinInstalled(PdmGuid);
            bool hasBom = IsAddinInstalled(BomGuid);
            bool hasCutList = IsAddinInstalled(CutListGuid);
            bool hasExport = IsAddinInstalled(ExportGuid);
            bool hasDrawing = IsAddinInstalled(DrawingGuid);

            Log(string.Format("BuildCommandsAndTabs: PDM={0} BOM={1} CutList={2} Export={3} Drawing={4}", hasPdm, hasBom, hasCutList, hasExport, hasDrawing));

            if (!hasPdm && !hasBom && !hasCutList && !hasExport && !hasDrawing)
                return;

            // Remove any prior cached command groups so SolidWorks always builds the full menu & tab fresh.
            foreach (int oldId in new[] { 681200, 681201, 681202, 681203, 681204, 681205, CommandGroupId })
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
                (int)swDocumentTypes_e.swDocNONE
                | (int)swDocumentTypes_e.swDocPART
                | (int)swDocumentTypes_e.swDocASSEMBLY
                | (int)swDocumentTypes_e.swDocDRAWING;

            int menuOnly = (int)swCommandItemType_e.swMenuItem;
            int tabOnly = (int)swCommandItemType_e.swToolbarItem;
            int idxFft = -1, idxBom = -1, idxCutList = -1, idxExport = -1, idxDrawing = -1;
            int idxWorkspace = -1, idxCheckOut = -1, idxCheckIn = -1, idxCancelCheckout = -1;
            int idxWriteVault = -1, idxRefUpdates = -1, idxRunExports = -1;

            // Tools > RRay Tools menu items (crisp unpadded labels)
            if (hasPdm)
                group.AddCommandItem2("PDM", -1, "Open PDM", "PDM", 0, "RunPdm", "EnablePdm", 1, menuOnly);
            if (hasBom)
                group.AddCommandItem2("BOM", -1, "Open BOM", "BOM", 1, "RunBom", "EnableBom", 2, menuOnly);
            if (hasCutList)
                group.AddCommandItem2("CutList", -1, "Label cut-list items", "CutList", 2, "RunCutList", "EnableCutList", 3, menuOnly);
            if (hasExport)
                group.AddCommandItem2("Export", -1, "Export STEP files and flat patterns", "Export", 3, "RunExport", "EnableExport", 4, menuOnly);
            if (hasDrawing)
                group.AddCommandItem2("Drawing", -1, "Open Drawing", "Drawing", 4, "RunDrawing", "EnableDrawing", 5, menuOnly);

            if (hasPdm)
            {
                group.AddSpacer2(-1, menuOnly);
                group.AddCommandItem2("Workspace Setup", -1, "Configure managed workspace", "Workspace Setup", 0, "RunPdmWorkspace", "EnablePdmWorkspace", 10, menuOnly);
                group.AddCommandItem2("Check Out for Editing", -1, "Check out the active vault file", "Check Out for Editing", 0, "RunPdmCheckOut", "EnablePdmCheckOut", 11, menuOnly);
                group.AddCommandItem2("Check In", -1, "Check in the active vault file", "Check In", 0, "RunPdmCheckIn", "EnablePdmCheckIn", 12, menuOnly);
                group.AddCommandItem2("Cancel Checkout", -1, "Cancel checkout of the active vault file", "Cancel Checkout", 0, "RunPdmCancelCheckout", "EnablePdmCancelCheckout", 13, menuOnly);
                group.AddCommandItem2("Write Vault Values", -1, "Write pending vault values to the active file", "Write Vault Values", 0, "RunPdmWriteVault", "EnablePdmWriteVault", 14, menuOnly);
                group.AddCommandItem2("Reference Updates", -1, "Repoint renamed or moved vault references", "Reference Updates", 0, "RunPdmRefUpdates", "EnablePdmRefUpdates", 15, menuOnly);
                group.AddCommandItem2("Run Exports", -1, "Run pending vault exports", "Run Exports", 0, "RunPdmRunExports", "EnablePdmRunExports", 16, menuOnly);
            }

            // CommandManager tab items (symmetric non-breaking spaces give each add-in section visual breathing room)
            const string padWide = "\u00A0\u00A0\u00A0\u00A0";
            const string padMed = "\u00A0\u00A0\u00A0";
            const string padTrail = "\u00A0\u00A0";
            if (hasPdm)
                idxFft = group.AddCommandItem2(padWide + "PDM" + padWide, -1, "Open PDM", "PDM", 0, "RunPdm", "EnablePdm", 101, tabOnly);
            if (hasBom)
                idxBom = group.AddCommandItem2(padWide + "BOM" + padWide, -1, "Open BOM", "BOM", 1, "RunBom", "EnableBom", 102, tabOnly);
            if (hasCutList)
                idxCutList = group.AddCommandItem2(padMed + "CutList" + padMed, -1, "Label cut-list items", "CutList", 2, "RunCutList", "EnableCutList", 103, tabOnly);
            if (hasExport)
                idxExport = group.AddCommandItem2(padMed + "Export" + padMed, -1, "Export STEP files and flat patterns", "Export", 3, "RunExport", "EnableExport", 104, tabOnly);
            if (hasDrawing)
                idxDrawing = group.AddCommandItem2(padMed + "Drawing" + padMed, -1, "Open Drawing", "Drawing", 4, "RunDrawing", "EnableDrawing", 105, tabOnly);

            if (hasPdm)
            {
                idxWorkspace = group.AddCommandItem2("Workspace Setup" + padTrail, -1, "Configure managed workspace", "Workspace Setup", 0, "RunPdmWorkspace", "EnablePdmWorkspace", 110, tabOnly);
                idxCheckOut = group.AddCommandItem2("Check Out" + padTrail, -1, "Check out the active vault file", "Check Out for Editing", 0, "RunPdmCheckOut", "EnablePdmCheckOut", 111, tabOnly);
                idxCheckIn = group.AddCommandItem2("Check In" + padTrail, -1, "Check in the active vault file", "Check In", 0, "RunPdmCheckIn", "EnablePdmCheckIn", 112, tabOnly);
                idxCancelCheckout = group.AddCommandItem2("Cancel Checkout" + padTrail, -1, "Cancel checkout of the active vault file", "Cancel Checkout", 0, "RunPdmCancelCheckout", "EnablePdmCancelCheckout", 113, tabOnly);
                idxWriteVault = group.AddCommandItem2("Write Vault Values" + padTrail, -1, "Write pending vault values to the active file", "Write Vault Values", 0, "RunPdmWriteVault", "EnablePdmWriteVault", 114, tabOnly);
                idxRefUpdates = group.AddCommandItem2("Reference Updates" + padTrail, -1, "Repoint renamed or moved vault references", "Reference Updates", 0, "RunPdmRefUpdates", "EnablePdmRefUpdates", 115, tabOnly);
                idxRunExports = group.AddCommandItem2("Run Exports" + padTrail, -1, "Run pending vault exports", "Run Exports", 0, "RunPdmRunExports", "EnablePdmRunExports", 116, tabOnly);
            }

            if (!group.Activate())
                throw new InvalidOperationException("Could not activate RRay Tools command group.");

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

            Log(string.Format("CommandIDs: PDM={0} BOM={1} CutList={2} Export={3} Drawing={4}",
                cmdFft, cmdAutoBom, cmdAutoCutList, cmdAutoExport, cmdDrawingEditor));

            // PDM section: large primary PDM button paired with compact stacked Vault actions
            TabItem[] pdmSection = NonZeroItems(
                Large(cmdFft),
                Compact(cmdFftWorkspace),
                Compact(cmdFftCheckOut),
                Compact(cmdFftCheckIn),
                Compact(cmdFftCancelCheckout),
                Compact(cmdFftWriteVault),
                Compact(cmdFftRefUpdates),
                Compact(cmdFftRunExports));

            // Distinct CommandManager section per add-in for each document type
            RebuildTab((int)swDocumentTypes_e.swDocPART,
                pdmSection,
                NonZeroItems(Large(cmdAutoCutList)),
                NonZeroItems(Large(cmdAutoExport)));

            RebuildTab((int)swDocumentTypes_e.swDocASSEMBLY,
                pdmSection,
                NonZeroItems(Large(cmdAutoBom)),
                NonZeroItems(Large(cmdAutoCutList)),
                NonZeroItems(Large(cmdAutoExport)));

            RebuildTab((int)swDocumentTypes_e.swDocDRAWING,
                pdmSection,
                NonZeroItems(Large(cmdDrawingEditor)));
        }

        private struct TabItem
        {
            public int CommandId;
            public int DisplayStyle;
        }

        private static TabItem Large(int commandId)
        {
            return new TabItem { CommandId = commandId, DisplayStyle = (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow };
        }

        private static TabItem Compact(int commandId)
        {
            return new TabItem { CommandId = commandId, DisplayStyle = (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextHorizontal };
        }

        private void RebuildTab(int documentType, params TabItem[][] sections)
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

            foreach (TabItem[] section in nonEmpty)
            {
                var box = tab.AddCommandTabBox();
                int[] ids = section.Select(item => item.CommandId).ToArray();
                int[] display = section.Select(item => item.DisplayStyle).ToArray();
                box.AddCommands(ids, display);
            }
        }

        private static TabItem[] NonZeroItems(params TabItem[] items)
        {
            return items.Where(item => item.CommandId != 0).ToArray();
        }

        // Dispatch helpers

        private object GetAddin(string guid)
        {
            if (swApp == null) return null;
            try { return swApp.GetAddInObject(guid); }
            catch { return null; }
        }

        private void Invoke(string guid, string toolName, string method)
        {
            try
            {
                object target = GetAddin(guid);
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

        // Public SolidWorks callbacks

        public void RunPdm() { Invoke(PdmGuid, "PDM", "ShowPdm"); }
        public int EnablePdm() { return QueryEnable(PdmGuid, "EnablePdm"); }

        public void RunPdmWorkspace() { Invoke(PdmGuid, "PDM", "ShowWorkspaceSetup"); }
        public int EnablePdmWorkspace() { return QueryEnable(PdmGuid, "EnableWorkspaceSetup"); }

        public void RunPdmCheckOut() { Invoke(PdmGuid, "PDM", "CheckOutActiveDocument"); }
        public int EnablePdmCheckOut() { return QueryEnable(PdmGuid, "EnableCheckOutActiveDocument"); }

        public void RunPdmCheckIn() { Invoke(PdmGuid, "PDM", "CheckInActiveDocument"); }
        public int EnablePdmCheckIn() { return QueryEnable(PdmGuid, "EnableCheckInActiveDocument"); }

        public void RunPdmCancelCheckout() { Invoke(PdmGuid, "PDM", "CancelCheckoutActiveDocument"); }
        public int EnablePdmCancelCheckout() { return QueryEnable(PdmGuid, "EnableCancelCheckoutActiveDocument"); }

        public void RunPdmWriteVault() { Invoke(PdmGuid, "PDM", "WriteVaultValuesActiveDocument"); }
        public int EnablePdmWriteVault() { return QueryEnable(PdmGuid, "EnableWriteVaultValuesActiveDocument"); }

        public void RunPdmRefUpdates() { Invoke(PdmGuid, "PDM", "MakeReferenceUpdates"); }
        public int EnablePdmRefUpdates() { return QueryEnable(PdmGuid, "EnableMakeReferenceUpdates"); }

        public void RunPdmRunExports() { Invoke(PdmGuid, "PDM", "RunExports"); }
        public int EnablePdmRunExports() { return QueryEnable(PdmGuid, "EnableRunExports"); }

        public void RunBom() { Invoke(BomGuid, "BOM", "ShowBom"); }
        public int EnableBom() { return QueryEnable(BomGuid, "EnableBom"); }

        public void RunCutList() { Invoke(CutListGuid, "CutList", "LabelCutList"); }
        public int EnableCutList() { return QueryEnable(CutListGuid, "CanLabel"); }

        public void RunExport() { Invoke(ExportGuid, "Export", "OpenExport"); }
        public int EnableExport() { return QueryEnable(ExportGuid, "CanOpen"); }

        public void RunDrawing() { Invoke(DrawingGuid, "Drawing", "ShowDrawing"); }
        public int EnableDrawing() { return QueryEnable(DrawingGuid, "EnableDrawing"); }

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
                string dir = Path.Combine(Path.GetTempPath(), "RRay", "Tools", "Icons");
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
                string dir = Path.Combine(Path.GetTempPath(), "RRay", "Tools", "Icons");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "rray-tools_16.png");
                using (var stream = typeof(SwAddin).Assembly.GetManifestResourceStream("RRay.Tools.launcher.png"))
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
                string dir = Path.Combine(Path.GetTempPath(), "RRay", "Tools");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "addin.log"), DateTime.Now.ToString("s") + " " + message + System.Environment.NewLine);
            }
            catch { }
        }
    }
}

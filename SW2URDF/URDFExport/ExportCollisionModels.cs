using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SW2URDF.UI;
using SW2URDF.URDF;
using System;
using System.Collections.Generic;
using System.IO;

namespace SW2URDF.URDFExport
{
    public partial class ExportHelper
    {
        private readonly List<string> collisionExportFailures = new List<string>();
        private readonly HashSet<string> primaryMeshPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> collisionPathCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        internal IMessageBox CollisionExportMessageBox = new MessageBoxHelper();

        private static string CollisionMeshName(Link link, int index)
        {
            return link.Name.Replace('/', '_') + "_collision_" + (index + 1) + ".STL";
        }

        private void PrepareCollisionExports(Link link)
        {
            if (!link.isFixedFrame)
            {
                primaryMeshPaths.Add(link.Name.Replace('/', '_') + ".STL");
                for (int i = 0; i < link.CollisionModels.Count; i++)
                {
                    string name = CollisionMeshName(link, i);
                    collisionPathCounts.TryGetValue(name, out int count);
                    collisionPathCounts[name] = count + 1;
                }
            }
            foreach (Link child in link.Children) PrepareCollisionExports(child);
        }

        private void SaveCollisionModels(Link link, string meshFilename)
        {
            if (link.isFixedFrame || link.CollisionModels.Count == 0) return;
            SelectionMgr selection = ActiveSWModel.SelectionManager;
            bool suspended = false;
            try
            {
                selection.SuspendSelectionList();
                suspended = true;
                SaveCollisionModelFiles(link, meshFilename);
            }
            catch (Exception e)
            {
                collisionExportFailures.Add(link.Name + ": additional collision export — " + e.Message);
                logger.Error("Could not prepare additional collision export for " + link.Name, e);
            }
            finally
            {
                if (suspended)
                {
                    try { selection.ResumeSelectionList2(false); }
                    catch (Exception e)
                    {
                        collisionExportFailures.Add(link.Name + ": could not restore selection — " + e.Message);
                        logger.Error("Could not restore selection after collision export.", e);
                    }
                }
            }
        }

        private void SaveCollisionModelFiles(Link link, string meshFilename)
        {
            string directory = Path.GetDirectoryName(meshFilename);
            // Read the document preference AFTER the original STL save: failed frame selection may fall back to "".
            string frame = ActiveSWModel.Extension.GetUserPreferenceString(
                (int)swUserPreferenceStringValue_e.swFileSaveAsCoordinateSystem,
                (int)swUserPreferenceOption_e.swDetailingNoOptionSpecified);
            for (int i = 0; i < link.CollisionModels.Count; i++)
            {
                string name = CollisionMeshName(link, i);
                string target = Path.Combine(directory, name);
                string temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".STL");
                ModelDoc2 temporaryPart = null;
                try
                {
                    if (primaryMeshPaths.Contains(name) || (collisionPathCounts.TryGetValue(name, out int count) && count > 1))
                        throw new IOException("Output filename conflicts with another link or collision model.");
                    CollisionModel item = link.CollisionModels[i];
                    item.Resolve(ActiveSWModel);
                    if (!item.IsResolved) throw new InvalidOperationException(item.LoadError);
                    MathTransform outputTransform = null;
                    if (!string.IsNullOrEmpty(frame))
                    {
                        MathTransform coordinateSystem = ActiveSWModel.Extension.GetCoordinateSystemTransformByName(frame);
                        if (coordinateSystem == null) throw new InvalidOperationException("Cannot resolve the STL output frame: " + frame);
                        outputTransform = coordinateSystem.Inverse();
                    }
                    var bodies = new List<Body2>();
                    if (item.IsBody) CopyCollisionBody(item.Body, item.Component, outputTransform, bodies);
                    else CollectCollisionBodies(item.Component, outputTransform, new HashSet<string>(), bodies);
                    if (bodies.Count == 0) throw new InvalidOperationException("No exportable CAD bodies were found.");

                    temporaryPart = (ModelDoc2)iSwApp.NewDocument(CollisionPartTemplate(), 0, 0, 0);
                    if (temporaryPart == null) throw new InvalidOperationException("Could not create the temporary export part.");
                    foreach (Body2 body in bodies)
                    {
                        if (((PartDoc)temporaryPart).CreateFeatureFromBody3(body, false, 0) == null)
                            throw new InvalidOperationException("Could not copy a CAD body into the temporary export part.");
                    }
                    SetLinkSpecificSTLPreferences("", link.STLQualityFine, temporaryPart);
                    int errors = 0, warnings = 0;
                    bool saved = temporaryPart.Extension.SaveAs(temporary, 0,
                        (int)swSaveAsOptions_e.swSaveAsOptions_Silent | (int)swSaveAsOptions_e.swSaveAsOptions_Copy,
                        null, ref errors, ref warnings);
                    if (!saved || errors != 0 || !File.Exists(temporary) || new FileInfo(temporary).Length < 84)
                        throw new IOException("STL save failed (errors=" + errors + ", warnings=" + warnings + ").");
                    using (var reader = new BinaryReader(File.OpenRead(temporary)))
                    {
                        reader.ReadBytes(80);
                        uint triangles = reader.ReadUInt32();
                        if (triangles == 0 || reader.BaseStream.Length != 84L + 50L * triangles)
                            throw new IOException("SolidWorks did not produce a nonempty binary STL.");
                    }
                    if (!CorrectSTLMesh(temporary)) throw new IOException("Could not normalize the STL header.");
                    if (File.Exists(target)) File.Replace(temporary, target, null);
                    else File.Move(temporary, target);
                    logger.Info(link.Name + ": Collision model " + (i + 1) + " (" + item.DisplayName + "): " +
                        target + ", " + bodies.Count + " bodies, frame '" + frame + "', warnings=" + warnings);
                }
                catch (Exception e)
                {
                    string failure = link.Name + " / collision " + (i + 1) + ": " + target + " — " + e.Message;
                    if (File.Exists(target)) failure += " The previous STL file was not updated.";
                    collisionExportFailures.Add(failure);
                    logger.Error("Additional collision export failed: " + failure, e);
                }
                finally
                {
                    try
                    {
                        if (temporaryPart != null) iSwApp.CloseDoc(temporaryPart.GetTitle());
                        int activateError = 0;
                        iSwApp.ActivateDoc3(ActiveSWModel.GetTitle(), false,
                            (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activateError);
                    }
                    catch (Exception e) { logger.Warn("Could not restore the active assembly after collision export.", e); }
                    try { if (File.Exists(temporary)) File.Delete(temporary); }
                    catch (Exception e) { logger.Warn("Could not remove temporary STL " + temporary, e); }
                }
            }
            logger.Info(link.Name + ": Collision export finished. Existing files with unused indices were not deleted.");
        }

        private string CollisionPartTemplate()
        {
            string template = iSwApp.GetDocumentTemplate((int)swDocumentTypes_e.swDocPART, "", 0, 0, 0);
            if (!string.IsNullOrEmpty(template) && File.Exists(template)) return template;
            template = iSwApp.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
            if (!string.IsNullOrEmpty(template) && File.Exists(template)) return template;
            int year = int.Parse(iSwApp.RevisionNumber().Split('.')[0]) + 1992;
            string templates = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData),
                "SOLIDWORKS", "SOLIDWORKS " + year, "templates");
            string[] files = Directory.Exists(templates) ? Directory.GetFiles(templates, "*.prtdot") : Array.Empty<string>();
            if (files.Length > 0) return files[0];
            throw new FileNotFoundException("Set a default SolidWorks part template before exporting collision models.");
        }

        private static void CollectCollisionBodies(Component2 component, MathTransform outputTransform,
            HashSet<string> visited, List<Body2> bodies)
        {
            if (!visited.Add(component.Name2)) return;
            if (component.IsSuppressed()) throw new InvalidOperationException("Component is suppressed: " + component.Name2);
            if (component.GetModelDoc2() == null) throw new InvalidOperationException("Resolve the component first: " + component.Name2);
            foreach (int type in new[] { (int)swBodyType_e.swSolidBody, (int)swBodyType_e.swSheetBody })
            {
                if (component.GetBodies3(type, out _) is object[] bodyObjects)
                    foreach (Body2 body in bodyObjects) CopyCollisionBody(body, component, outputTransform, bodies);
            }
            if (component.GetChildren() is object[] children)
                foreach (Component2 child in children) CollectCollisionBodies(child, outputTransform, visited, bodies);
        }

        private static void CopyCollisionBody(Body2 source, Component2 component, MathTransform outputTransform, List<Body2> bodies)
        {
            Body2 copy = source.Copy();
            if (copy == null) throw new InvalidOperationException("Could not copy body " + source.Name);
            if (component.Transform2 != null && !copy.ApplyTransform(component.Transform2))
                throw new InvalidOperationException("Could not apply component instance placement.");
            if (outputTransform != null && !copy.ApplyTransform(outputTransform))
                throw new InvalidOperationException("Could not apply the STL output coordinate frame.");
            bodies.Add(copy);
        }

        private void ReportCollisionFailures()
        {
            if (collisionExportFailures.Count > 0)
                CollisionExportMessageBox.Show("The original export completed, but additional collision STL export failed for " +
                    collisionExportFailures.Count + " item(s):\n\n" + string.Join("\n", collisionExportFailures) +
                    "\n\nSee the export log for details.");
        }
    }
}

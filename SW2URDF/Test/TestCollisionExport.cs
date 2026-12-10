using Moq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;
using SW2URDF.UI;
using SW2URDF.URDF;
using SW2URDF.URDFExport;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows;
using Xunit;

namespace SW2URDF.Test
{
    [Collection("Requires SW Test Collection")]
    public class TestCollisionExport : SW2URDFTest
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        public TestCollisionExport(SWTestFixture fixture) : base(fixture) { }

        private ModelDoc2 NewDocument(string template)
        {
            string path = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData),
                "SOLIDWORKS", "SOLIDWORKS 2025", "templates", template);
            ModelDoc2 model = SwApp.NewDocument(path, 0, 0, 0);
            Assert.NotNull(model);
            return model;
        }

        private static void Save(ModelDoc2 model, string filename)
        {
            int errors = 0, warnings = 0;
            Assert.True(model.Extension.SaveAs(filename, 0, (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                null, ref errors, ref warnings));
            Assert.Equal(0, errors);
        }

        private Component2 Insert(ModelDoc2 model, string filename, double angle, double x, double y, double z)
        {
            Component2 component = ((AssemblyDoc)model).AddComponent5(filename, 0, "", false, "", x, y, z);
            Assert.NotNull(component);
            MathUtility math = SwApp.GetMathUtility();
            component.Transform2 = math.CreateTransform(new double[] {
                Math.Cos(angle), Math.Sin(angle), 0, -Math.Sin(angle), Math.Cos(angle), 0, 0, 0, 1,
                x, y, z, 1, 0, 0, 0 });
            return component;
        }

        private ExportHelper Prepare(out Component2 nested, out Component2 direct, out List<string> failures)
        {
            SwApp.CloseAllDocuments(true);
            string directory = CreateRandomTempDirectory();
            ModelDoc2 part = NewDocument("gb_part.prtdot");
            Modeler modeler = SwApp.GetModeler();
            foreach (double x in new[] { 0.12, 0.21 })
            {
                Body2 box = modeler.CreateBodyFromBox3(new double[] { x, -0.07, 0.031, 0, 0, 1, 0.037, 0.061, 0.023 });
                Assert.NotNull(((PartDoc)part).CreateFeatureFromBody3(box, false, 0));
            }
            string partFile = Path.Combine(directory, "two_boxes.SLDPRT");
            Save(part, partFile);
            ModelDoc2 subassembly = NewDocument("gb_assembly.asmdot");
            Insert(subassembly, partFile, 0.4, 0.08, -0.2, 0.1);
            Insert(subassembly, partFile, -0.7, -0.3, 0.17, -0.08);
            string subFile = Path.Combine(directory, "repeated.SLDASM");
            Save(subassembly, subFile);
            ModelDoc2 assembly = NewDocument("gb_assembly.asmdot");
            nested = Insert(assembly, subFile, 0.9, 0.23, 0.15, -0.12);
            direct = Insert(assembly, partFile, -0.35, -0.22, -0.1, 0.3);
            Insert(assembly, partFile, 0, 3, 4, 5);
            var messages = new Mock<IMessageBox>();
            failures = new List<string>();
            List<string> captured = failures;
            messages.Setup(m => m.Show(It.IsAny<string>())).Callback<string>(s => {
                if (s.StartsWith("The original export completed")) captured.Add(s);
            }).Returns(MessageBoxResult.OK);
            URDFPackage.MessageBox = messages.Object;
            var helper = new ExportHelper(SwApp) { SavePath = directory, PackageName = "collision_test" };
            helper.StepExportMessageBox = messages.Object;
            helper.CollisionExportMessageBox = messages.Object;
            var link = new Link { Name = "arm_link" };
            link.SWComponents.Add(direct);
            helper.URDFRobot = new Robot();
            helper.URDFRobot.SetBaseLink(link);
            string sketch = (string)typeof(ExportHelper).GetMethod("Setup3DSketch", Private).Invoke(helper, null);
            typeof(ExportHelper).GetField("referenceSketchName", Private).SetValue(helper, sketch);
            var origin = new Origin(true);
            origin.SetXYZ(new[] { 0.17, -0.13, 0.09 });
            origin.SetRPY(new[] { 0.21, -0.32, 0.63 });
            typeof(ExportHelper).GetMethod("CreateRefOrigin", Private, null, new[] { typeof(Origin), typeof(string) }, null)
                .Invoke(helper, new object[] { origin, "collision_frame" });
            link.Joint.CoordinateSystemName = "collision_frame";
            Assert.True(helper.CreateRobotFromTreeView(new LinkNode(link)));
            Assert.True(link.Inertial.Mass.Value > 0);
            Save(assembly, Path.Combine(directory, "collision_model.SLDASM"));
            return helper;
        }

        private static Body2 FirstBody(Component2 component)
        {
            return (Body2)((object[])component.GetBodies3((int)swBodyType_e.swSolidBody, out _))[0];
        }

        private static List<CollisionModel> TwoItems(ModelDoc2 assembly, Component2 nested, Component2 direct)
        {
            return new List<CollisionModel> { CollisionModel.Capture(assembly, nested, null),
                CollisionModel.Capture(assembly, FirstBody(direct), direct) };
        }

        private string MeshPath(ExportHelper helper, string filename)
        {
            return Path.Combine(helper.SavePath, helper.PackageName, "meshes", filename);
        }

        private List<double[]> ExpectedCorners(Component2 component, Body2 body, MathTransform inverse)
        {
            var result = new List<double[]>();
            if (body != null)
            {
                MathUtility math = SwApp.GetMathUtility();
                foreach (Vertex vertex in (object[])body.GetVertices())
                {
                    MathPoint point = math.CreatePoint(vertex.GetPoint());
                    point = point.MultiplyTransform(component.Transform2);
                    point = point.MultiplyTransform(inverse);
                    result.Add((double[])point.ArrayData);
                }
            }
            else
            {
                if (component.GetBodies3((int)swBodyType_e.swSolidBody, out _) is object[] bodies)
                    foreach (Body2 item in bodies) result.AddRange(ExpectedCorners(component, item, inverse));
                if (component.GetChildren() is object[] children)
                    foreach (Component2 child in children) result.AddRange(ExpectedCorners(child, null, inverse));
            }
            return result;
        }

        private static void AssertSTL(string filename, List<double[]> expected, int triangles)
        {
            var vertices = new List<double[]>();
            using (var reader = new BinaryReader(File.OpenRead(filename)))
            {
                Assert.All(reader.ReadBytes(80), value => Assert.Equal((byte)0, value));
                Assert.Equal((uint)triangles, reader.ReadUInt32());
                for (int i = 0; i < triangles; i++)
                {
                    reader.ReadBytes(12);
                    for (int j = 0; j < 3; j++) vertices.Add(new double[] { reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() });
                    reader.ReadUInt16();
                }
                Assert.Equal(reader.BaseStream.Length, reader.BaseStream.Position);
            }
            Func<double[], double[], double> distance = (x, y) => Math.Sqrt(Enumerable.Range(0, 3).Sum(i => Math.Pow(x[i] - y[i], 2)));
            double max = expected.Max(point => vertices.Min(vertex => distance(point, vertex)));
            Assert.True(max <= 1e-5, "CAD corner/STL difference: " + max + " m");
            Assert.True(vertices.Max(point => expected.Min(vertex => distance(point, vertex))) <= 1e-5,
                "The STL contains geometry outside the selected model.");
            Console.WriteLine(Path.GetFileName(filename) + ": " + triangles + " triangles; max corner error=" + max + " m");
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void TestCollisionModelGeometryAndOriginalOutputs(int count)
        {
            ExportHelper helper = Prepare(out var nested, out var direct, out var failures);
            ModelDoc2 assembly = helper.ActiveSWModel;
            MathTransform frame = assembly.Extension.GetCoordinateSystemTransformByName("collision_frame");
            MathTransform inverse = frame.Inverse();
            var nestedCorners = ExpectedCorners(nested, null, inverse);
            var bodyCorners = ExpectedCorners(direct, FirstBody(direct), inverse);
            helper.ExportRobot();
            Assert.Empty(failures);
            byte[] originalMesh = File.ReadAllBytes(MeshPath(helper, "arm_link.STL"));
            string originalURDF = File.ReadAllText(Path.Combine(helper.SavePath, helper.PackageName, "urdf", helper.PackageName + ".urdf"));
            string originalCSV = File.ReadAllText(Path.Combine(helper.SavePath, helper.PackageName, "urdf", helper.PackageName + ".csv"));
            helper.URDFRobot.BaseLink.CollisionModels = TwoItems(assembly, nested, direct).Take(count).ToList();
            CommonSwOperations.HideComponents(assembly, new List<Component2> { nested });
            object[] components = ((AssemblyDoc)assembly).GetComponents(false);
            string[] hidden = CommonSwOperations.FindHiddenComponents(components).OrderBy(s => s).ToArray();
            helper.ExportRobot();
            Assert.Empty(failures);
            Assert.Equal(count, Directory.GetFiles(Path.GetDirectoryName(MeshPath(helper, "arm_link.STL")), "*_collision_*.STL").Length);
            if (count > 0) AssertSTL(MeshPath(helper, "arm_link_collision_1.STL"), nestedCorners, 48);
            if (count > 1) AssertSTL(MeshPath(helper, "arm_link_collision_2.STL"), bodyCorners, 12);
            Assert.Equal(originalMesh, File.ReadAllBytes(MeshPath(helper, "arm_link.STL")));
            // STEP entity numbering and timestamps vary between saves: compare the reimported CAD geometry.
            AssertSTEPGeometry(MeshPath(helper, "arm_link.STEP"), ExpectedCorners(direct, null, inverse));
            Assert.Equal(originalURDF, File.ReadAllText(Path.Combine(helper.SavePath, helper.PackageName, "urdf", helper.PackageName + ".urdf")));
            Assert.Equal(originalCSV, File.ReadAllText(Path.Combine(helper.SavePath, helper.PackageName, "urdf", helper.PackageName + ".csv")));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(MeshPath(helper, "arm_link.STL")), "*_collision_*.STEP"));
            components = ((AssemblyDoc)assembly).GetComponents(false);
            Assert.Equal(hidden, CommonSwOperations.FindHiddenComponents(components).OrderBy(s => s));
            Assert.Equal(assembly.GetTitle(), ((ModelDoc2)SwApp.ActiveDoc).GetTitle());
            Console.WriteLine("Collision model test output: " + Path.Combine(helper.SavePath, helper.PackageName));
            SwApp.CloseAllDocuments(true);
        }

        private void AssertSTEPGeometry(string filename, List<double[]> expected)
        {
            ModelDoc2 active = SwApp.ActiveDoc;
            int errors = 0;
            object data = SwApp.GetImportFileData(filename);
            ModelDoc2 imported = SwApp.LoadFile4(filename, "r", data, ref errors);
            Assert.NotNull(imported);
            try
            {
                var actual = new List<double[]>();
                if (imported.GetType() == (int)swDocumentTypes_e.swDocPART)
                {
                    foreach (Body2 body in (object[])((PartDoc)imported).GetBodies2((int)swBodyType_e.swSolidBody, false))
                        foreach (Vertex vertex in (object[])body.GetVertices()) actual.Add((double[])vertex.GetPoint());
                }
                else
                {
                    MathUtility math = SwApp.GetMathUtility();
                    foreach (Component2 component in (object[])((AssemblyDoc)imported).GetComponents(false))
                    {
                        if (component.GetBodies3((int)swBodyType_e.swSolidBody, out _) is object[] bodies)
                            foreach (Body2 body in bodies)
                                foreach (Vertex vertex in (object[])body.GetVertices())
                                {
                                    MathPoint point = math.CreatePoint(vertex.GetPoint());
                                    point = point.MultiplyTransform(component.Transform2);
                                    actual.Add((double[])point.ArrayData);
                                }
                    }
                }
                Assert.Equal(expected.Count, actual.Count);
                Assert.All(expected, p => Assert.True(actual.Any(v => Enumerable.Range(0, 3).Sum(a => Math.Pow(v[a] - p[a], 2)) <= 1e-10)));
            }
            finally
            {
                SwApp.CloseDoc(imported.GetTitle());
                errors = 0;
                SwApp.ActivateDoc3(active.GetTitle(), false, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref errors);
            }
        }

        [Fact]
        public void TestCollisionReferencesSurviveSaveReopenAndClone()
        {
            ExportHelper helper = Prepare(out var nested, out var direct, out _);
            Link link = helper.URDFRobot.BaseLink;
            link.CollisionModels = TwoItems(helper.ActiveSWModel, nested, direct);
            var clone = link.Clone();
            clone.CollisionModels[0].DisplayName = "changed clone";
            Assert.NotEqual(clone.CollisionModels[0].DisplayName, link.CollisionModels[0].DisplayName);
            Assert.True(clone.CollisionModels[0].SameSelection(link.CollisionModels[0]));
            Assert.False(link.CollisionModels[0].SameSelection(CollisionModel.Capture(helper.ActiveSWModel, direct, null)));
            var merger = new SW2URDF.URDFExport.URDFMerge.TreeMerger(true, true, true, true);
            var merged = (Link)merger.GetType().GetMethod("MergeLink", Private).Invoke(merger, new object[] { link, new Link() });
            Assert.Equal(2, merged.CollisionModels.Count);
            Assert.True(merged.CollisionModels[1].SameSelection(link.CollisionModels[1]));
            ConfigurationSerialization.SaveConfigTreeXML(SwApp, helper.ActiveSWModel, new LinkNode(link), false);
            string filename = helper.ActiveSWModel.GetPathName();
            Save(helper.ActiveSWModel, filename);
            SwApp.CloseAllDocuments(true);
            int errors = 0, warnings = 0;
            ModelDoc2 reopened = SwApp.OpenDoc6(filename, (int)swDocumentTypes_e.swDocASSEMBLY,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings);
            Assert.NotNull(reopened);
            LinkNode loaded = ConfigurationSerialization.LoadBaseNodeFromModel(reopened, out bool error);
            Assert.False(error);
            var missing = new List<string>();
            CommonSwOperations.LoadSWComponents(reopened, loaded, missing);
            Assert.Equal(2, loaded.Link.CollisionModels.Count);
            Assert.All(loaded.Link.CollisionModels, item => Assert.True(item.IsResolved, item.LoadError));
            Assert.False(loaded.Link.CollisionModels[0].IsBody);
            Assert.True(loaded.Link.CollisionModels[1].IsBody);
            Assert.Equal(link.CollisionModels.Select(i => i.DisplayName), loaded.Link.CollisionModels.Select(i => i.DisplayName));
            ModelDoc2 old = OpenSWDocument("4_WHEELER");
            LinkNode legacy = ConfigurationSerialization.LoadBaseNodeFromModel(old, out error);
            Assert.Empty(legacy.Link.CollisionModels);
            SwApp.CloseAllDocuments(true);
        }

        [Theory]
        [InlineData(false, MeshExportFormat.STL)]
        [InlineData(true, MeshExportFormat.THREEDXML)]
        public void TestCollisionOtherModesAreSkipped(bool meshes, MeshExportFormat format)
        {
            ExportHelper helper = Prepare(out var nested, out var direct, out var failures);
            helper.URDFRobot.BaseLink.CollisionModels = TwoItems(helper.ActiveSWModel, nested, direct);
            helper.ExportRobot(meshes, format);
            Assert.Empty(failures);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(MeshPath(helper, "arm_link.STL")), "*_collision_*.STL"));
            SwApp.CloseAllDocuments(true);
        }

        [Fact]
        public void TestCollisionFailuresKeepIndicesAndContinue()
        {
            ExportHelper helper = Prepare(out var nested, out var direct, out var failures);
            List<CollisionModel> items = TwoItems(helper.ActiveSWModel, nested, direct);
            items.Insert(0, new CollisionModel { DisplayName = "deleted model", Reference = new byte[] { 1, 2, 3 } });
            helper.URDFRobot.BaseLink.CollisionModels = items;
            var frameLink = new Link(helper.URDFRobot.BaseLink) { Name = "reference_only", isFixedFrame = true };
            frameLink.CollisionModels.Add(items[2].Clone());
            helper.URDFRobot.BaseLink.Children.Add(frameLink);
            string locked = MeshPath(helper, "arm_link_collision_2.STL");
            Directory.CreateDirectory(Path.GetDirectoryName(locked));
            File.WriteAllText(locked, "old mesh");
            string stale = MeshPath(helper, "arm_link_collision_99.STL");
            File.WriteAllText(stale, "old unused mesh");
            bool binary = SwApp.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swSTLBinaryFormat);
            int units = SwApp.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swExportStlUnits);
            using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read)) helper.ExportRobot();
            Assert.Single(failures);
            Assert.Contains("collision 1", failures[0]);
            Assert.Contains("collision 2", failures[0]);
            Assert.Contains("previous STL file was not updated", failures[0]);
            Assert.Equal("old mesh", File.ReadAllText(locked));
            Assert.Equal("old unused mesh", File.ReadAllText(stale));
            Assert.False(File.Exists(MeshPath(helper, "arm_link_collision_1.STL")));
            Assert.True(File.Exists(MeshPath(helper, "arm_link_collision_3.STL")));
            Assert.False(File.Exists(MeshPath(helper, "reference_only_collision_1.STL")));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(locked), ".*.STL"));
            Assert.Equal(binary, SwApp.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swSTLBinaryFormat));
            Assert.Equal(units, SwApp.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swExportStlUnits));
            Assert.Equal(3, items.Count);
            Assert.Contains("Additional collision export failed", File.ReadAllText(Path.Combine(helper.SavePath, helper.PackageName, "export.log")));
            Assert.True(File.Exists(Path.Combine(helper.SavePath, helper.PackageName, "urdf", helper.PackageName + ".csv")));
            SwApp.CloseAllDocuments(true);
        }

        [Fact]
        public void TestCollisionFilenameConflictDoesNotOverwritePrimaryMesh()
        {
            ExportHelper helper = Prepare(out var nested, out var direct, out var failures);
            helper.URDFRobot.BaseLink.CollisionModels.Add(CollisionModel.Capture(helper.ActiveSWModel, nested, null));
            var child = new Link(helper.URDFRobot.BaseLink) { Name = "arm_link_collision_1" };
            child.Joint.CoordinateSystemName = "collision_frame";
            child.SWComponents.Add(direct);
            helper.URDFRobot.BaseLink.Children.Add(child);
            helper.ExportRobot();
            Assert.Single(failures);
            Assert.Contains("conflicts", failures[0]);
            Assert.Equal(File.ReadAllBytes(MeshPath(helper, "arm_link.STL")),
                File.ReadAllBytes(MeshPath(helper, "arm_link_collision_1.STL")));
            SwApp.CloseAllDocuments(true);
        }

        [Fact]
        public void TestCollisionSelectionSwitchingAndMissingEntries()
        {
            // WinForms drag/drop and the SolidWorks PropertyManager require an STA thread.
            Exception failure = null;
            var thread = new System.Threading.Thread(() =>
            {
                try { CheckCollisionSelectionSwitchingAndMissingEntries(); }
                catch (Exception e) { failure = e; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        private void CheckCollisionSelectionSwitchingAndMissingEntries()
        {
            ExportHelper helper = Prepare(out var nested, out var direct, out _);
            var pm = new ExportPropertyManager(SwApp);
            pm.Show();
            try
            {
                LinkNode first = (LinkNode)pm.Tree.Nodes[0];
                first.Link.SWComponents.Add(direct);
                first.Link.CollisionModels = TwoItems(helper.ActiveSWModel, nested, direct);
                first.Link.CollisionModels.Insert(1, new CollisionModel { DisplayName = "missing body", IsBody = true,
                    Reference = new byte[] { 9, 8, 7 }, OwnerReference = new byte[] { 6 } });
                pm.FillPropertyManager(first);
                LinkNode second = pm.CreateEmptyNode(first);
                first.Nodes.Add(second);
                pm.SwitchActiveNodes(second);
                Assert.Equal(3, first.Link.CollisionModels.Count);
                Assert.Single(first.Link.SWComponents);
                Assert.False(first.Link.CollisionModels[1].IsResolved);
                pm.SwitchActiveNodes(first);
                var selector = (PropertyManagerPageSelectionbox)typeof(ExportPropertyManager).GetField("collisionSelection", Private).GetValue(pm);
                var order = (PropertyManagerPageListbox)typeof(ExportPropertyManager).GetField("collisionOrder", Private).GetValue(pm);
                Assert.Equal(2, selector.ItemCount);
                Assert.Equal(3, order.ItemCount);
                Assert.Contains("unavailable", order.get_ItemText(1));
                order.CurrentSelection = 1;
                typeof(ExportPropertyManager).GetMethod("RemoveCollisionSelection", Private).Invoke(pm, new object[] { false });
                Assert.Equal(2, first.Link.CollisionModels.Count);
                pm.SwitchActiveNodes(second);
                Assert.Empty(second.Link.CollisionModels);
                pm.SwitchActiveNodes(first);
                typeof(ExportPropertyManager).GetMethod("RemoveCollisionSelection", Private).Invoke(pm, new object[] { true });
                Assert.Empty(first.Link.CollisionModels);
                Assert.Single(first.Link.SWComponents);
            }
            finally { pm.Close(false); SwApp.CloseAllDocuments(true); }
        }
    }
}

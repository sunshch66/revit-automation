using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;

namespace CodexGoldenReferenceAudit
{
    public class App : IExternalApplication
    {
        private static UIControlledApplication _controlled;
        private static bool _ran;

        public Result OnStartup(UIControlledApplication application)
        {
            _controlled = application;
            application.Idling += OnIdling;
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            try { application.Idling -= OnIdling; } catch { }
            return Result.Succeeded;
        }

        private static void OnIdling(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            if (_ran) return;
            _ran = true;
            try { if (_controlled != null) _controlled.Idling -= OnIdling; } catch { }
            UIApplication uiapp = sender as UIApplication;
            if (uiapp == null) return;
            new Auditor().Run(uiapp);
        }
    }

    public class Auditor
    {
        private readonly string FamilyPath = @"C:\Users\User\OneDrive - taiwan20211120\00. Codex\Family\滿液式冰水機組-KLFW-240.rfa";
        private readonly string OutputRoot = @"C:\Users\User\OneDrive - taiwan20211120\00. Codex\Family\GoldenReference_Audit";
        private readonly List<string> Notes = new List<string>();
        private readonly List<string> FlexRows = new List<string>();
        private readonly List<string> TransformRows = new List<string>();
        private readonly Dictionary<string, int> ClassCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> CategoryCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> DetailBuckets = new Dictionary<string, int>();
        private int SolidCount;
        private int MeshCount;
        private int FaceCount;
        private int EdgeCount;
        private int TriangleCount;
        private double TotalSolidVolume;

        public void Run(UIApplication uiapp)
        {
            Directory.CreateDirectory(OutputRoot);
            string statusPath = Path.Combine(OutputRoot, "audit-status.txt");
            File.WriteAllText(statusPath, "START " + DateTime.Now.ToString("s") + Environment.NewLine, Encoding.UTF8);
            Document doc = null;
            bool openedByAudit = false;
            try
            {
                doc = uiapp.Application.Documents.Cast<Document>().FirstOrDefault(d =>
                    d.IsFamilyDocument && string.Equals(d.PathName, FamilyPath, StringComparison.OrdinalIgnoreCase));
                if (doc == null)
                {
                    doc = uiapp.Application.OpenDocumentFile(FamilyPath);
                    openedByAudit = true;
                }
                if (!doc.IsFamilyDocument) throw new InvalidOperationException("Golden Reference 不是 Family Document。");

                WriteAudit(uiapp.Application, doc);
                File.AppendAllText(statusPath, "COMPLETE " + DateTime.Now.ToString("s") + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(OutputRoot, "audit-error.txt"), ex.ToString(), Encoding.UTF8);
                File.AppendAllText(statusPath, "ERROR " + DateTime.Now.ToString("s") + Environment.NewLine + ex.Message, Encoding.UTF8);
            }
            finally
            {
                if (openedByAudit && doc != null)
                {
                    try { doc.Close(false); } catch { }
                }
            }
        }

        private void WriteAudit(Autodesk.Revit.ApplicationServices.Application app, Document doc)
        {
            BasicFileInfo bfi = BasicFileInfo.Extract(FamilyPath);
            FileInfo fi = new FileInfo(FamilyPath);
            Family owner = doc.OwnerFamily;
            FamilyManager fm = doc.FamilyManager;
            List<Element> elements = new FilteredElementCollector(doc).WhereElementIsNotElementType().ToElements().ToList();

            foreach (Element e in elements)
            {
                AddCount(ClassCounts, e.GetType().Name);
                AddCount(CategoryCounts, SafeCategory(e));
                InspectGeometry(e);
            }

            List<ReferencePlane> refs = new FilteredElementCollector(doc).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>().OrderBy(x => x.Name).ToList();
            List<Level> levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(x => x.Elevation).ToList();
            List<FamilyParameter> fparams = fm.Parameters.Cast<FamilyParameter>().OrderBy(x => x.Definition.Name).ToList();
            List<ConnectorElement> connectors = new FilteredElementCollector(doc).OfClass(typeof(ConnectorElement)).Cast<ConnectorElement>().OrderBy(x => x.Id.IntegerValue).ToList();
            List<FamilyInstance> nested = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().ToList();
            List<Material> materials = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().OrderBy(x => x.Name).ToList();
            List<Dimension> dimensions = new FilteredElementCollector(doc).OfClass(typeof(Dimension)).Cast<Dimension>().ToList();
            List<GenericForm> forms = new FilteredElementCollector(doc).OfClass(typeof(GenericForm)).Cast<GenericForm>().ToList();
            List<ImportInstance> imports = new FilteredElementCollector(doc).OfClass(typeof(ImportInstance)).Cast<ImportInstance>().ToList();
            List<DirectShape> directShapes = new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>().ToList();
            List<FreeFormElement> freeForms = new FilteredElementCollector(doc).OfClass(typeof(FreeFormElement)).Cast<FreeFormElement>().ToList();

            WriteReferencePlanes(refs);
            WriteLevels(levels);
            WriteParameters(fm, fparams);
            WriteConnectors(connectors, fm);
            WriteNestedFamilies(nested);
            WriteMaterials(materials, fparams);
            WriteVisibility(forms, nested, fm);
            WriteConstraints(dimensions, fparams);
            RunFlexTests(doc, fm, fparams);
            RunProjectTransformTests(app);

            int lockedDims = dimensions.Count(d => SafeLocked(d));
            int labeledDims = dimensions.Count(d => SafeFamilyLabel(d) != null);
            int formulaParams = fparams.Count(p => !string.IsNullOrWhiteSpace(p.Formula));
            int sharedParams = fparams.Count(p => p.IsShared);
            int instanceParams = fparams.Count(p => p.IsInstance);
            int associatedParams = fparams.Count(p => p.AssociatedParameters != null && p.AssociatedParameters.Size > 0);
            int schedulable = ViewSchedule.GetValidCategoriesForSchedule().Contains(owner.FamilyCategory.Id) ? 1 : 0;

            StringBuilder md = new StringBuilder();
            md.AppendLine("# Golden Reference 唯讀建模稽核報告");
            md.AppendLine();
            md.AppendLine("- 稽核時間：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            md.AppendLine("- Golden Reference：`" + FamilyPath + "`");
            md.AppendLine("- SHA256：`" + Sha256(FamilyPath) + "`");
            md.AppendLine("- 檔案大小：" + fi.Length.ToString("N0") + " bytes");
            md.AppendLine("- Revit 儲存版本：" + bfi.Format);
            md.AppendLine("- 稽核方式：Revit API 唯讀開啟；所有 Flex／變形測試均在記憶體交易中 RollBack；原檔未儲存、未升級。");
            md.AppendLine();
            md.AppendLine("## 1. Family 基礎結構");
            md.AppendLine();
            md.AppendLine("|項目|稽核結果|");
            md.AppendLine("|---|---|");
            md.AppendLine("|Family Category|" + owner.FamilyCategory.Name + " (`" + owner.FamilyCategory.Id.IntegerValue + "`)|");
            md.AppendLine("|Family Placement Type|" + owner.FamilyPlacementType + "|");
            md.AppendLine("|Family Template|已儲存 RFA 不保留可驗證的原始 RFT 路徑；依 Category／Placement／內建參考面判定模板類型，不虛構模板檔名|");
            md.AppendLine("|Family Type 數量|" + fm.Types.Size + "|");
            md.AppendLine("|Reference Plane|" + refs.Count + "|");
            md.AppendLine("|Reference Level|" + levels.Count + "|");
            md.AppendLine("|Family Parameter|" + fparams.Count + "（Instance " + instanceParams + "、Type " + (fparams.Count-instanceParams) + "、Shared " + sharedParams + "、Formula " + formulaParams + "）|");
            md.AppendLine("|有元素參數關聯的 Family Parameter|" + associatedParams + "|");
            md.AppendLine("|Connector|" + connectors.Count + "|");
            md.AppendLine("|Nested Family Instance|" + nested.Count + "|");
            md.AppendLine("|Material|" + materials.Count + "|");
            md.AppendLine("|可建立 Schedule|" + (schedulable == 1 ? "是" : "否") + "|");
            md.AppendLine();
            md.AppendLine("## 2. Native Geometry 與複雜度");
            md.AppendLine();
            md.AppendLine("|項目|數量／結果|");
            md.AppendLine("|---|---:|");
            foreach (var kv in ClassCounts.OrderByDescending(x => x.Value).ThenBy(x => x.Key))
                md.AppendLine("|" + kv.Key + "|" + kv.Value + "|");
            md.AppendLine("|GenericForm 合計|" + forms.Count + "|");
            md.AppendLine("|ImportInstance|" + imports.Count + "|");
            md.AppendLine("|DirectShape|" + directShapes.Count + "|");
            md.AppendLine("|FreeFormElement|" + freeForms.Count + "|");
            md.AppendLine("|解析到的 Solid|" + SolidCount + "|");
            md.AppendLine("|解析到的 Mesh|" + MeshCount + "|");
            md.AppendLine("|Faces / Edges|" + FaceCount + " / " + EdgeCount + "|");
            md.AppendLine("|Mesh Triangles|" + TriangleCount + "|");
            md.AppendLine("|Solid 總體積（ft³，含重複巢狀幾何可能）|" + TotalSolidVolume.ToString("0.###", CultureInfo.InvariantCulture) + "|");
            md.AppendLine();
            md.AppendLine("**禁用格式檢查：** " + ((imports.Count == 0 && directShapes.Count == 0 && freeForms.Count == 0 && MeshCount == 0) ? "未發現 ImportInstance、DirectShape、FreeFormElement 或直接 Mesh。" : "發現需人工追查的非標準／匯入類幾何，詳見元素類型統計。"));
            md.AppendLine();
            md.AppendLine("## 3. Detail Level／Visibility");
            md.AppendLine();
            foreach (var kv in DetailBuckets.OrderBy(x => x.Key)) md.AppendLine("- " + kv.Key + "：" + kv.Value);
            md.AppendLine("- 詳細逐元素結果：`Visibility_DetailLevel.csv`");
            md.AppendLine();
            md.AppendLine("## 4. Constraints／Flexibility");
            md.AppendLine();
            md.AppendLine("- Dimension：" + dimensions.Count + "；Locked：" + lockedDims + "；Labeled：" + labeledDims + "；Unlabeled：" + (dimensions.Count-labeledDims) + "。");
            md.AppendLine("- Formula 參數：" + formulaParams + "；具元素參數關聯：" + associatedParams + "。");
            md.AppendLine("- 記憶體內 Flex 測試：" + FlexRows.Count + " 個可寫入 Length 參數，結果見 `Flex_Test.csv`。");
            md.AppendLine("- 專案內 Copy／Rotate／Mirror／Array 測試結果見 `Transform_Test.csv`。");
            md.AppendLine();
            md.AppendLine("## 5. Connector 結論");
            md.AppendLine();
            md.AppendLine("- Connector 數量：" + connectors.Count + "；逐一 Origin、方向、半徑、系統分類與參數完整列於 `Connectors.csv`。");
            md.AppendLine("- 是否達到新任務要求，必須以 `Connectors.csv` 中 Diameter、System Classification、Flow Direction、Connection Type、Description、Flow Configuration、Origin 是否齊全判斷，不能只看外觀接管。");
            md.AppendLine();
            md.AppendLine("## 6. Golden Reference 作為最低標準的判定原則");
            md.AppendLine();
            md.AppendLine("1. 新族的原生幾何種類、細節分層、法蘭／端蓋／螺栓圖樣、控制箱與底座不得低於本報告量化結果。");
            md.AppendLine("2. 新族必須保留可排程、可標註、可旋轉、可鏡射、可複製、可陣列及可連管能力，並以實際測試而非口頭宣稱驗收。");
            md.AppendLine("3. Golden Reference 中任何缺失不應複製到新族；新族需在 Connector 完整性、Assumption 管理、材質參數、Detail Level 與維護性上補強。");
            md.AppendLine("4. PDF 為尺寸第一順位；Golden Reference 只在 PDF／型錄缺漏時提供建模品質與做法下限，不得覆蓋 PDF 已知尺寸。");
            md.AppendLine();
            md.AppendLine("## 7. 附件索引");
            md.AppendLine();
            md.AppendLine("- `ReferencePlanes.csv`");
            md.AppendLine("- `ReferenceLevels.csv`");
            md.AppendLine("- `FamilyParameters.csv`");
            md.AppendLine("- `Connectors.csv`");
            md.AppendLine("- `NestedFamilies.csv`");
            md.AppendLine("- `Materials.csv`");
            md.AppendLine("- `Visibility_DetailLevel.csv`");
            md.AppendLine("- `Constraints.csv`");
            md.AppendLine("- `Flex_Test.csv`");
            md.AppendLine("- `Transform_Test.csv`");
            md.AppendLine("- `ElementClassCounts.csv`");
            md.AppendLine("- `ElementCategoryCounts.csv`");
            if (Notes.Count > 0)
            {
                md.AppendLine();
                md.AppendLine("## 稽核備註");
                md.AppendLine();
                foreach (string n in Notes) md.AppendLine("- " + n);
            }
            File.WriteAllText(Path.Combine(OutputRoot, "GoldenReference_唯讀稽核報告.md"), md.ToString(), new UTF8Encoding(true));
            WriteDictionary("ElementClassCounts.csv", "ElementClass,Count", ClassCounts);
            WriteDictionary("ElementCategoryCounts.csv", "Category,Count", CategoryCounts);
        }

        private void WriteReferencePlanes(List<ReferencePlane> refs)
        {
            List<string> rows = new List<string> { "ElementId,Name,BubbleX_mm,BubbleY_mm,BubbleZ_mm,FreeX_mm,FreeY_mm,FreeZ_mm,NormalX,NormalY,NormalZ,ElementParameters" };
            foreach (ReferencePlane r in refs)
                rows.Add(Csv(r.Id.IntegerValue, r.Name, Mm(r.BubbleEnd.X), Mm(r.BubbleEnd.Y), Mm(r.BubbleEnd.Z), Mm(r.FreeEnd.X), Mm(r.FreeEnd.Y), Mm(r.FreeEnd.Z), F(r.Normal.X), F(r.Normal.Y), F(r.Normal.Z), ElementParameters(r)));
            WriteLines("ReferencePlanes.csv", rows);
        }

        private void WriteLevels(List<Level> levels)
        {
            List<string> rows = new List<string> { "ElementId,Name,Elevation_mm,ElementParameters" };
            foreach (Level l in levels) rows.Add(Csv(l.Id.IntegerValue, l.Name, Mm(l.Elevation), ElementParameters(l)));
            WriteLines("ReferenceLevels.csv", rows);
        }

        private void WriteParameters(FamilyManager fm, List<FamilyParameter> ps)
        {
            List<string> rows = new List<string> { "Name,ParameterId,GroupTypeId,DataTypeId,StorageType,InstanceOrType,Shared,GUID,Formula,Reporting,ReadOnly,UserModifiable,AssociatedElementParameters,CurrentTypeValue" };
            foreach (FamilyParameter p in ps)
            {
                string guid = "";
                try { if (p.IsShared) guid = p.GUID.ToString(); } catch { }
                string associated = "";
                try { associated = string.Join("; ", p.AssociatedParameters.Cast<Parameter>().Select(x => x.Element.Id.IntegerValue + ":" + x.Definition.Name)); } catch { }
                rows.Add(Csv(p.Definition.Name, p.Id.IntegerValue, SafeTypeId(() => p.Definition.GetGroupTypeId()), SafeTypeId(() => p.Definition.GetDataType()), p.StorageType, p.IsInstance ? "Instance" : "Type", p.IsShared, guid, p.Formula, p.IsReporting, p.IsReadOnly, p.UserModifiable, associated, CurrentValue(fm, p)));
            }
            WriteLines("FamilyParameters.csv", rows);
        }

        private void WriteConnectors(List<ConnectorElement> cs, FamilyManager fm)
        {
            List<string> rows = new List<string> { "ElementId,Name,Domain,SystemClassification,FlowDirection,Shape,Radius_mm,Diameter_mm,OriginX_mm,OriginY_mm,OriginZ_mm,NormalX,NormalY,NormalZ,IsPrimary,ElementParameters,AssociatedFamilyParameters" };
            foreach (ConnectorElement c in cs)
            {
                List<string> ep = new List<string>();
                List<string> assoc = new List<string>();
                foreach (Parameter p in c.Parameters)
                {
                    ep.Add(p.Definition.Name + "=" + ParamValue(p));
                    try
                    {
                        FamilyParameter fp = fm.GetAssociatedFamilyParameter(p);
                        if (fp != null) assoc.Add(p.Definition.Name + "->" + fp.Definition.Name);
                    }
                    catch { }
                }
                XYZ n = c.CoordinateSystem != null ? c.CoordinateSystem.BasisZ : XYZ.Zero;
                rows.Add(Csv(c.Id.IntegerValue, SafeName(c), c.Domain, c.SystemClassification, c.Direction, c.Shape, Mm(c.Radius), Mm(c.Radius * 2.0), Mm(c.Origin.X), Mm(c.Origin.Y), Mm(c.Origin.Z), F(n.X), F(n.Y), F(n.Z), c.IsPrimary, string.Join(" | ", ep), string.Join(" | ", assoc.Distinct())));
            }
            WriteLines("Connectors.csv", rows);
        }

        private void WriteNestedFamilies(List<FamilyInstance> xs)
        {
            List<string> rows = new List<string> { "ElementId,FamilyName,TypeName,Category,Shared,Mirrored,HandFlipped,FacingFlipped,Location,HostId,SuperComponentId" };
            foreach (FamilyInstance x in xs)
            {
                Family f = x.Symbol != null ? x.Symbol.Family : null;
                rows.Add(Csv(x.Id.IntegerValue, f == null ? "" : f.Name, x.Symbol == null ? "" : x.Symbol.Name, SafeCategory(x), f != null && IsFamilyShared(f), x.Mirrored, x.HandFlipped, x.FacingFlipped, LocationText(x.Location), x.Host == null ? "" : x.Host.Id.IntegerValue.ToString(), x.SuperComponent == null ? "" : x.SuperComponent.Id.IntegerValue.ToString()));
            }
            WriteLines("NestedFamilies.csv", rows);
        }

        private void WriteMaterials(List<Material> ms, List<FamilyParameter> fps)
        {
            HashSet<string> materialParams = new HashSet<string>(fps.Where(p => SafeTypeId(() => p.Definition.GetDataType()).IndexOf("material", StringComparison.OrdinalIgnoreCase) >= 0).Select(p => p.Definition.Name));
            List<string> rows = new List<string> { "ElementId,Name,Class,ColorRGB,Transparency,Shininess,Smoothness,FamilyMaterialParameters" };
            foreach (Material m in ms) rows.Add(Csv(m.Id.IntegerValue, m.Name, m.MaterialClass, m.Color.Red + "/" + m.Color.Green + "/" + m.Color.Blue, m.Transparency, m.Shininess, m.Smoothness, string.Join(";", materialParams)));
            WriteLines("Materials.csv", rows);
        }

        private void WriteVisibility(List<GenericForm> forms, List<FamilyInstance> nested, FamilyManager fm)
        {
            List<string> rows = new List<string> { "ElementId,ElementClass,Name,Category,Coarse,Medium,Fine,FrontBack,LeftRight,TopBottom,PlanRCPCut,OnlyWhenCut,VisibilityParameter,AssociatedFamilyParameter" };
            foreach (GenericForm g in forms)
            {
                FamilyElementVisibility v = null;
                try { v = g.GetVisibility(); } catch { }
                string key = v == null ? "Unknown" : (v.IsShownInCoarse ? "C" : "-") + (v.IsShownInMedium ? "M" : "-") + (v.IsShownInFine ? "F" : "-");
                AddCount(DetailBuckets, key);
                Parameter vp = g.get_Parameter(BuiltInParameter.GEOM_VISIBILITY_PARAM);
                FamilyParameter ap = null;
                try { if (vp != null) ap = fm.GetAssociatedFamilyParameter(vp); } catch { }
                rows.Add(Csv(g.Id.IntegerValue, g.GetType().Name, SafeName(g), SafeCategory(g), V(v, x => x.IsShownInCoarse), V(v, x => x.IsShownInMedium), V(v, x => x.IsShownInFine), V(v, x => x.IsShownInFrontBack), V(v, x => x.IsShownInLeftRight), V(v, x => x.IsShownInTopBottom), V(v, x => x.IsShownInPlanRCPCut), V(v, x => x.IsShownOnlyWhenCut), vp == null ? "" : ParamValue(vp), ap == null ? "" : ap.Definition.Name));
            }
            foreach (FamilyInstance x in nested)
            {
                Parameter vp = x.get_Parameter(BuiltInParameter.GEOM_VISIBILITY_PARAM);
                FamilyParameter ap = null;
                try { if (vp != null) ap = fm.GetAssociatedFamilyParameter(vp); } catch { }
                AddCount(DetailBuckets, "NestedFamilyInstance（以巢狀族內部設定為準）");
                rows.Add(Csv(x.Id.IntegerValue, x.GetType().Name, x.Symbol == null ? "" : x.Symbol.Name, SafeCategory(x), "Nested", "Nested", "Nested", "", "", "", "", "", vp == null ? "" : ParamValue(vp), ap == null ? "" : ap.Definition.Name));
            }
            WriteLines("Visibility_DetailLevel.csv", rows);
        }

        private void WriteConstraints(List<Dimension> ds, List<FamilyParameter> fps)
        {
            List<string> rows = new List<string> { "ElementId,Name,DimensionType,Locked,FamilyLabel,ReferenceCount,SegmentCount,ValueString" };
            foreach (Dimension d in ds)
            {
                FamilyParameter fl = SafeFamilyLabel(d);
                rows.Add(Csv(d.Id.IntegerValue, SafeName(d), d.DimensionShape, SafeLocked(d), fl == null ? "" : fl.Definition.Name, d.References == null ? 0 : d.References.Size, d.NumberOfSegments, d.ValueString));
            }
            foreach (FamilyParameter p in fps.Where(p => !string.IsNullOrWhiteSpace(p.Formula))) rows.Add(Csv(p.Id.IntegerValue, p.Definition.Name, "FormulaParameter", "", p.Definition.Name, p.AssociatedParameters.Size, "", p.Formula));
            WriteLines("Constraints.csv", rows);
        }

        private void RunFlexTests(Document doc, FamilyManager fm, List<FamilyParameter> ps)
        {
            FlexRows.Add("Parameter,OriginalInternal,TestInternal,Result,Message");
            FamilyType originalType = fm.CurrentType;
            foreach (FamilyParameter p in ps)
            {
                string dataType = SafeTypeId(() => p.Definition.GetDataType());
                if (p.StorageType != StorageType.Double || dataType.IndexOf("length", StringComparison.OrdinalIgnoreCase) < 0 || p.IsReadOnly || p.IsReporting || p.IsDeterminedByFormula) continue;
                double original;
                try { if (fm.CurrentType == null || !fm.CurrentType.AsDouble(p).HasValue) continue; original = fm.CurrentType.AsDouble(p).Value; } catch { continue; }
                if (double.IsNaN(original) || double.IsInfinity(original)) continue;
                double delta = Math.Max(Math.Abs(original) * 0.01, UnitUtils.ConvertToInternalUnits(1.0, UnitTypeId.Millimeters));
                double test = original + delta;
                Transaction t = new Transaction(doc, "Codex Golden Reference temporary flex test");
                string result = "PASS";
                string message = "Regenerate succeeded; transaction rolled back";
                try
                {
                    t.Start();
                    fm.Set(p, test);
                    doc.Regenerate();
                }
                catch (Exception ex)
                {
                    result = "FAIL";
                    message = ex.GetType().Name + ": " + ex.Message;
                }
                finally
                {
                    try { if (t.GetStatus() == TransactionStatus.Started) t.RollBack(); } catch { }
                }
                FlexRows.Add(Csv(p.Definition.Name, F(original), F(test), result, message));
            }
            try { if (originalType != null) fm.CurrentType = originalType; } catch { }
            WriteLines("Flex_Test.csv", FlexRows);
        }

        private void RunProjectTransformTests(Autodesk.Revit.ApplicationServices.Application app)
        {
            TransformRows.Add("Operation,Result,Message");
            Document pdoc = null;
            try
            {
                pdoc = app.NewProjectDocument(UnitSystem.Metric);
                Family fam = null;
                Transaction load = new Transaction(pdoc, "Temporary load for Golden Reference transform audit");
                load.Start();
                bool loaded = pdoc.LoadFamily(FamilyPath, out fam);
                load.Commit();
                TransformRows.Add(Csv("Load", loaded && fam != null ? "PASS" : "FAIL", loaded ? "Loaded into unsaved temporary project" : "LoadFamily returned false"));
                if (fam == null) throw new InvalidOperationException("Family 無法載入暫存專案。");
                FamilySymbol sym = fam.GetFamilySymbolIds().Select(id => pdoc.GetElement(id) as FamilySymbol).FirstOrDefault();
                if (sym == null) throw new InvalidOperationException("找不到 FamilySymbol。");
                Level level = new FilteredElementCollector(pdoc).OfClass(typeof(Level)).Cast<Level>().OrderBy(x => x.Elevation).FirstOrDefault();
                if (level == null) throw new InvalidOperationException("暫存專案無 Level。");
                Transaction t = new Transaction(pdoc, "Temporary transform tests");
                t.Start();
                if (!sym.IsActive) sym.Activate();
                FamilyInstance inst = pdoc.Create.NewFamilyInstance(XYZ.Zero, sym, level, StructuralType.NonStructural);
                pdoc.Regenerate();
                TestTransform("Place", () => { if (inst == null) throw new Exception("No instance"); });
                TestTransform("Copy", () => ElementTransformUtils.CopyElement(pdoc, inst.Id, new XYZ(15, 0, 0)));
                TestTransform("Rotate", () => ElementTransformUtils.RotateElement(pdoc, inst.Id, Line.CreateBound(XYZ.Zero, XYZ.BasisZ), Math.PI / 2.0));
                TestTransform("Mirror", () => ElementTransformUtils.MirrorElement(pdoc, inst.Id, Plane.CreateByNormalAndOrigin(XYZ.BasisX, XYZ.Zero)));
                TestTransform("Array", () => LinearArray.Create(pdoc, pdoc.ActiveView, inst.Id, 2, new XYZ(20, 0, 0), ArrayAnchorMember.Second));
                pdoc.Regenerate();
                t.RollBack();
            }
            catch (Exception ex)
            {
                TransformRows.Add(Csv("ProjectSandbox", "FAIL", ex.GetType().Name + ": " + ex.Message));
            }
            finally
            {
                if (pdoc != null) try { pdoc.Close(false); } catch { }
            }
            WriteLines("Transform_Test.csv", TransformRows);
        }

        private void TestTransform(string name, Action action)
        {
            try { action(); TransformRows.Add(Csv(name, "PASS", "Temporary project test succeeded; no file saved")); }
            catch (Exception ex) { TransformRows.Add(Csv(name, "FAIL", ex.GetType().Name + ": " + ex.Message)); }
        }

        private void InspectGeometry(Element e)
        {
            try
            {
                Options o = new Options { ComputeReferences = false, IncludeNonVisibleObjects = true, DetailLevel = ViewDetailLevel.Fine };
                GeometryElement ge = e.get_Geometry(o);
                if (ge != null) InspectGeometryElement(ge);
            }
            catch (Exception ex) { Notes.Add("Geometry 解析略過 ElementId " + e.Id.IntegerValue + "：" + ex.Message); }
        }

        private void InspectGeometryElement(GeometryElement ge)
        {
            foreach (GeometryObject go in ge)
            {
                Solid s = go as Solid;
                if (s != null && s.Faces.Size > 0)
                {
                    SolidCount++; FaceCount += s.Faces.Size; EdgeCount += s.Edges.Size;
                    try { TotalSolidVolume += s.Volume; } catch { }
                    continue;
                }
                Mesh m = go as Mesh;
                if (m != null) { MeshCount++; TriangleCount += m.NumTriangles; continue; }
                GeometryInstance gi = go as GeometryInstance;
                if (gi != null)
                {
                    GeometryElement nested = gi.GetInstanceGeometry();
                    if (nested != null) InspectGeometryElement(nested);
                }
            }
        }

        private static string CurrentValue(FamilyManager fm, FamilyParameter p)
        {
            try
            {
                if (fm.CurrentType == null) return "<no current type>";
                if (p.StorageType == StorageType.Double) return fm.CurrentType.AsDouble(p).HasValue ? F(fm.CurrentType.AsDouble(p).Value) : "";
                if (p.StorageType == StorageType.Integer) return fm.CurrentType.AsInteger(p).HasValue ? fm.CurrentType.AsInteger(p).Value.ToString(CultureInfo.InvariantCulture) : "";
                if (p.StorageType == StorageType.String) return fm.CurrentType.AsString(p) ?? "";
                if (p.StorageType == StorageType.ElementId) { ElementId id = fm.CurrentType.AsElementId(p); return id == null ? "" : id.IntegerValue.ToString(); }
            }
            catch (Exception ex) { return "<" + ex.GetType().Name + ">"; }
            return "";
        }

        private static string ParamValue(Parameter p)
        {
            if (p == null) return "";
            try
            {
                string v = p.AsValueString();
                if (!string.IsNullOrWhiteSpace(v)) return v;
                if (p.StorageType == StorageType.String) return p.AsString() ?? "";
                if (p.StorageType == StorageType.Integer) return p.AsInteger().ToString(CultureInfo.InvariantCulture);
                if (p.StorageType == StorageType.Double) return F(p.AsDouble());
                if (p.StorageType == StorageType.ElementId) return p.AsElementId().IntegerValue.ToString();
            }
            catch { }
            return "";
        }

        private static string ElementParameters(Element e)
        {
            try { return string.Join(" | ", e.Parameters.Cast<Parameter>().Select(p => p.Definition.Name + "=" + ParamValue(p))); }
            catch { return ""; }
        }

        private static bool IsFamilyShared(Family f)
        {
            try
            {
                Parameter p = f.get_Parameter(BuiltInParameter.FAMILY_SHARED);
                return p != null && p.AsInteger() == 1;
            }
            catch { return false; }
        }

        private static string SafeTypeId(Func<ForgeTypeId> getter) { try { ForgeTypeId id = getter(); return id == null ? "" : id.TypeId; } catch { return ""; } }
        private static string SafeCategory(Element e) { try { return e.Category == null ? "<No Category>" : e.Category.Name; } catch { return "<Error>"; } }
        private static string SafeName(Element e) { try { return e.Name ?? ""; } catch { return ""; } }
        private static bool SafeLocked(Dimension d) { try { return d.IsLocked; } catch { return false; } }
        private static FamilyParameter SafeFamilyLabel(Dimension d) { try { return d.FamilyLabel; } catch { return null; } }
        private static string LocationText(Location l)
        {
            LocationPoint p = l as LocationPoint;
            if (p != null) return "Point(" + Mm(p.Point.X) + "," + Mm(p.Point.Y) + "," + Mm(p.Point.Z) + ")mm";
            LocationCurve c = l as LocationCurve;
            if (c != null) return "Curve";
            return "";
        }
        private static string V(FamilyElementVisibility v, Func<FamilyElementVisibility, bool> getter) { try { return v == null ? "" : getter(v).ToString(); } catch { return ""; } }
        private static void AddCount(Dictionary<string, int> d, string k) { if (string.IsNullOrWhiteSpace(k)) k = "<Blank>"; d[k] = d.ContainsKey(k) ? d[k] + 1 : 1; }
        private static string Mm(double feet) { return UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Millimeters).ToString("0.###", CultureInfo.InvariantCulture); }
        private static string F(double x) { return x.ToString("0.########", CultureInfo.InvariantCulture); }
        private static string Csv(params object[] xs) { return string.Join(",", xs.Select(x => "\"" + (x == null ? "" : x.ToString()).Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"")); }
        private void WriteLines(string name, IEnumerable<string> rows) { File.WriteAllLines(Path.Combine(OutputRoot, name), rows, new UTF8Encoding(true)); }
        private void WriteDictionary(string name, string header, Dictionary<string, int> d) { WriteLines(name, new[] { header }.Concat(d.OrderByDescending(x => x.Value).ThenBy(x => x.Key).Select(x => Csv(x.Key, x.Value)))); }
        private static string Sha256(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var s = File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "");
        }
    }
}

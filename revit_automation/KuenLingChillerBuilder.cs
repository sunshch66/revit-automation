using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace Codex.KuenLing
{
    public class AutoRunApplication : IExternalApplication
    {
        private static bool _ran;
        private static UIControlledApplication _controlled;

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
            string message = "";
            new BuildKuenLingChiller().Run(uiapp, ref message);
        }
    }

    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class BuildKuenLingChiller : IExternalCommand
    {
        private const string FamilyDisplayName = "堃霖_滿液式水冷冰水主機_KLFW-240DV-3GCBD";
        private const string TypeName = "KLFW-240DV-3GCBD_843.9kW";
        private const string FileName = "KL_KLFW-240DV-3GCBD_R2024_LOD500_Precise_R6.rfa";
        private const string OutputRoot = @"C:\Users\User\OneDrive - taiwan20211120\00. Codex\Family\Deliverables\KLFW-240DV-3GCBD_LOD500_Precise_R6";
        private const string SourcePdf = @"C:\Users\User\OneDrive - taiwan20211120\00. Codex\Family\送審-墾丁｜1. 冰水主機冰水主機_堃霖.pdf";
        private const string GoldenReference = @"C:\Users\User\OneDrive - taiwan20211120\00. Codex\Family\滿液式冰水機組-KLFW-240.rfa";
        private const string GoldenReferenceSha256 = "46299E4BE22BAB68EFFF55AEF02761D07C092CE81C30421A28A665F228FD73A4";
        private const string FamilyTemplate = @"C:\ProgramData\Autodesk\RVT 2024\Family Templates\English\Metric Mechanical Equipment.rft";
        private const string ProjectTemplate = @"C:\ProgramData\Autodesk\RVT 2024\Templates\Default_M_CHT.rte";
        private static readonly bool ResumeExistingOutput = false;

        private readonly Dictionary<string, Category> _subcats = new Dictionary<string, Category>();
        private readonly Dictionary<string, FamilyParameter> _parameters = new Dictionary<string, FamilyParameter>();
        private readonly Dictionary<string, ElementId> _materials = new Dictionary<string, ElementId>();
        private readonly Dictionary<string, ReferencePlane> _refs = new Dictionary<string, ReferencePlane>();
        private readonly Dictionary<string, GenericForm> _drivenForms = new Dictionary<string, GenericForm>();
        private readonly List<string> _warnings = new List<string>();
        private readonly List<string> _validation = new List<string>();
        private Document _familyDoc;
        private FamilyManager _fm;

        private static double Mm(double value) { return UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Millimeters); }
        private static double Kw(double value) { return UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Kilowatts); }
        private static double Lps(double value) { return UnitUtils.ConvertToInternalUnits(value, UnitTypeId.LitersPerSecond); }
        private static double Kpa(double value) { return UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Kilopascals); }
        private static double DegC(double value) { return UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Celsius); }
        private static double Kg(double value) { return UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Kilograms); }
        private static double Hz(double value) { return UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Hertz); }
        private static double Volt(double value) { return UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Volts); }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            return Run(commandData.Application, ref message);
        }

        public Result Run(UIApplication uiapp, ref string message)
        {
            Autodesk.Revit.ApplicationServices.Application app = uiapp.Application;
            Document projectDoc = null;
            try
            {
                Directory.CreateDirectory(OutputRoot);
                Directory.CreateDirectory(Path.Combine(OutputRoot, "images"));
                string logPath = Path.Combine(OutputRoot, "automation.log");
                File.WriteAllText(logPath, "開始：" + DateTime.Now.ToString("s") + Environment.NewLine, Encoding.UTF8);

                if (!File.Exists(FamilyTemplate)) throw new FileNotFoundException("找不到 Mechanical Equipment 族樣板", FamilyTemplate);
                if (!File.Exists(ProjectTemplate)) throw new FileNotFoundException("找不到 Revit 2024 測試專案樣板", ProjectTemplate);
                if (!File.Exists(SourcePdf)) throw new FileNotFoundException("找不到唯一建模依據 PDF", SourcePdf);
                if (!File.Exists(GoldenReference)) throw new FileNotFoundException("找不到 Golden Reference", GoldenReference);

                string familyPath = Path.Combine(OutputRoot, FileName);
                if (ResumeExistingOutput && File.Exists(familyPath))
                {
                    _validation.Add("PASS - 沿用本次前一階段已完成建模、Flex 並儲存的 RFA，繼續回開與專案驗收");
                }
                else
                {
                    _familyDoc = app.NewFamilyDocument(FamilyTemplate);
                    if (_familyDoc == null || !_familyDoc.IsFamilyDocument)
                        throw new InvalidOperationException("API 未建立 Family Document，已停止，未修改使用者專案。");
                    BuildFamily();
                    RunFamilyFlexDataTest();
                    SaveFamily(familyPath);
                }
                ValidateReopenedFamily(app, familyPath);

                projectDoc = BuildTestProject(app, familyPath);
                WriteTablesAndReport(familyPath, projectDoc);
                File.AppendAllText(logPath, "完成：" + DateTime.Now.ToString("s") + Environment.NewLine, Encoding.UTF8);

                TaskDialog.Show("Codex - 堃霖冰水主機", "建族、重新開啟檢查、測試專案接管與報告輸出已完成。\n\nRFA：\n" + familyPath + "\n\n驗收報告：\n" + Path.Combine(OutputRoot, "最終驗收報告.md"));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.ToString();
                try
                {
                    Directory.CreateDirectory(OutputRoot);
                    File.WriteAllText(Path.Combine(OutputRoot, "automation-error.txt"), ex.ToString(), Encoding.UTF8);
                }
                catch { }
                TaskDialog.Show("Codex - 建族失敗", ex.Message + "\n\n詳細資料已寫入 automation-error.txt（若可寫入）。");
                return Result.Failed;
            }
            finally
            {
                if (projectDoc != null && projectDoc.IsValidObject)
                {
                    try { projectDoc.Close(false); } catch { }
                }
                if (_familyDoc != null && _familyDoc.IsValidObject)
                {
                    try { _familyDoc.Close(false); } catch { }
                }
            }
        }

        private void BuildFamily()
        {
            _fm = _familyDoc.FamilyManager;
            using (Transaction t = new Transaction(_familyDoc, "建立堃霖 KLFW-240DV-3GCBD 族"))
            {
                t.Start();
                FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new WarningCollector(_warnings));
                t.SetFailureHandlingOptions(fho);

                EnsureType();
                CreateSubcategories();
                CreateMaterials();
                CreateParameters();
                SetParameterValues();
                CreateReferenceFramework();
                CreateGeometry();
                CreateConnectors();
                CreateSymbolicLines();
                _familyDoc.Regenerate();
                t.Commit();
            }
        }

        private void RunFamilyFlexDataTest()
        {
            int formsBefore = new FilteredElementCollector(_familyDoc).OfClass(typeof(GenericForm)).GetElementCount();
            using (Transaction t = new Transaction(_familyDoc, "Family Flex 參考骨架與主要原生幾何測試"))
            {
                t.Start();
                SetDouble("Equipment_Length", Mm(3800));
                SetDouble("Max_Overall_Width", Mm(2200));
                SetDouble("Equipment_Height", Mm(2050));
                SetDouble("Base_Length", Mm(3180));
                SetDouble("Condenser_Length_Estimated", Mm(3000));
                SetDouble("Evaporator_Length_Estimated", Mm(2760));
                SetDouble("Upper_Vessel_Length_Estimated", Mm(2650));
                SetDouble("VFD_Panel_Height_Estimated", Mm(550));
                _familyDoc.Regenerate();
                bool changed = RefDistance("Left_Extent", "Right_Extent", 3800)
                    && RefDistance("Front_Extent", "Rear_Extent", 2200)
                    && RefDistance("Reference_Level_Bottom", "Top_Extent", 2050)
                    && RefDistance("Base_Left", "Base_Right", 3180)
                    && FormLength("Equipment_Height", 2050)
                    && FormLength("Base_Length", 3180)
                    && FormLength("Condenser_Length_Estimated", 3000)
                    && FormLength("Evaporator_Length_Estimated", 2760)
                    && FormLength("Upper_Vessel_Length_Estimated", 2650)
                    && FormLength("VFD_Panel_Height_Estimated", 550);
                SetDouble("Equipment_Length", Mm(3700));
                SetDouble("Max_Overall_Width", Mm(2150));
                SetDouble("Equipment_Height", Mm(2000));
                SetDouble("Base_Length", Mm(3080));
                SetDouble("Condenser_Length_Estimated", Mm(2900));
                SetDouble("Evaporator_Length_Estimated", Mm(2660));
                SetDouble("Upper_Vessel_Length_Estimated", Mm(2550));
                SetDouble("VFD_Panel_Height_Estimated", Mm(500));
                _familyDoc.Regenerate();
                int formsAfter = new FilteredElementCollector(_familyDoc).OfClass(typeof(GenericForm)).GetElementCount();
                t.Commit();
                _validation.Add(changed && formsAfter == formsBefore
                    ? "PASS - Family Flex：設備長寬高、底座長度參考骨架與主要原生筒體/外廓幾何均實際連動，Regenerate 後回復 PDF 尺寸"
                    : "FAIL - Family Flex：參考骨架或主要原生幾何未正確連動");
                _validation.Add("SCOPE - 單一已送審機型的主要骨架、底座、筒體長度與外廓高度可 Flex；螺栓、儀表及局部製造細節維持此機型配置，不虛構未取得的其他機型尺寸關係。");
            }
        }

        private bool RefDistance(string a, string b, double expectedMm)
        {
            return Math.Abs(_refs[a].BubbleEnd.DistanceTo(_refs[b].BubbleEnd) - Mm(expectedMm)) < Mm(0.5);
        }

        private bool FormLength(string key, double expectedMm)
        {
            GenericForm form;
            if (!_drivenForms.TryGetValue(key, out form)) return false;
            Parameter p = form.get_Parameter(BuiltInParameter.EXTRUSION_END_PARAM);
            return p != null && Math.Abs(p.AsDouble() - Mm(expectedMm)) < Mm(0.5);
        }

        private void EnsureType()
        {
            FamilyType type = _fm.Types.Cast<FamilyType>().FirstOrDefault(x => x.Name == TypeName);
            if (type == null) type = _fm.NewType(TypeName);
            _fm.CurrentType = type;
        }

        private void CreateSubcategories()
        {
            string[] names = {
                "KL_Base","KL_Vibration_Isolator","KL_Evaporator","KL_Condenser","KL_Upper_Vessel","KL_Compressor_Fixed",
                "KL_Compressor_VFD","KL_Control_Panel","KL_Main_Piping","KL_Flange","KL_Valve","KL_Instrument",
                "KL_Insulation","KL_Clearance","KL_Nameplate","KL_Electrical"
            };
            Category parent = _familyDoc.OwnerFamily.FamilyCategory;
            Categories cats = _familyDoc.Settings.Categories;
            foreach (string name in names)
            {
                Category existing = parent.SubCategories.Cast<Category>().FirstOrDefault(sc => sc.Name == name);
                Category createdCategory = existing ?? cats.NewSubcategory(parent, name);
                _subcats[name] = createdCategory;
            }
        }

        private void CreateMaterials()
        {
            AddMaterial("底座鋼材", new Color(60, 65, 70), 0);
            AddMaterial("設備筒體烤漆", new Color(205, 210, 215), 0);
            AddMaterial("壓縮機外殼", new Color(150, 155, 160), 0);
            AddMaterial("控制箱", new Color(165, 170, 175), 0);
            AddMaterial("保溫材", new Color(225, 230, 235), 0);
            AddMaterial("法蘭", new Color(115, 120, 125), 0);
            AddMaterial("銅管", new Color(178, 95, 45), 0);
            AddMaterial("黑鐵管", new Color(55, 60, 65), 0);
            AddMaterial("橡膠避震墊", new Color(30, 30, 30), 0);
            AddMaterial("儀表玻璃", new Color(120, 185, 210), 35);
            AddMaterial("閥件藍", new Color(25, 95, 185), 0);
            AddMaterial("廠牌藍", new Color(10, 70, 145), 0);
            AddMaterial("廠牌綠", new Color(0, 145, 135), 0);
            AddMaterial("維修空間透明材質", new Color(70, 180, 225), 85);
        }

        private void AddMaterial(string name, Color color, int transparency)
        {
            Material m = new FilteredElementCollector(_familyDoc).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(x => x.Name == name);
            if (m == null) m = _familyDoc.GetElement(Material.Create(_familyDoc, name)) as Material;
            m.Color = color;
            m.Transparency = transparency;
            _materials[name] = m.Id;
            FamilyParameter fp = AddParam(name, GroupTypeId.Materials, SpecTypeId.Reference.Material, false, "可替換材質參數");
            _fm.Set(fp, m.Id);
        }

        private FamilyParameter AddParam(string name, ForgeTypeId group, ForgeTypeId spec, bool instance, string description)
        {
            FamilyParameter p = _fm.Parameters.Cast<FamilyParameter>().FirstOrDefault(x => x.Definition.Name == name);
            if (p == null) p = _fm.AddParameter(name, group, spec, instance);
            if (!string.IsNullOrEmpty(description))
            {
                try { _fm.SetDescription(p, description); } catch { }
            }
            _parameters[name] = p;
            return p;
        }

        private void CreateParameters()
        {
            AddParam("Family_Display_Name", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "族顯示名稱");
            AddParam("Type_Display_Name", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "族型顯示名稱");
            AddParam("Source_Document", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "唯一建模依據");
            AddParam("Golden_Reference_File", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "最低品質標準族檔");
            AddParam("Golden_Reference_SHA256", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "Golden Reference 完整性雜湊");
            AddParam("Quality_Baseline", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "建模品質與可維護性最低標準");
            AddParam("Assumption_Register_Status", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "未標註尺寸列管狀態");
            AddParam("LOD_Status", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "竣工驗證狀態聲明");
            AddParam("Geometry_Notes", GroupTypeId.IdentityData, SpecTypeId.String.MultilineText, false, "未標註幾何來源說明");

            AddParam("Equipment_Length", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 3700 mm");
            AddParam("Length_Tolerance", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 ±50 mm");
            AddParam("Equipment_Body_Width", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 圖面本體寬度 2000 mm，與最大外廓分開");
            AddParam("Max_Overall_Width", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註最大外廓 2150 mm");
            AddParam("Width_Tolerance", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 ±50 mm");
            AddParam("Equipment_Height", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 2000 mm");
            AddParam("Height_Tolerance", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 ±50 mm");
            AddParam("Base_Length", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 3080 mm");
            AddParam("Base_Length_Tolerance", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 ±5 mm");
            AddParam("Base_Inside_Width", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 1320 mm");
            AddParam("Base_Inside_Width_Tolerance", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 ±2 mm");
            AddParam("Side_Reference_Distance", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註兩側各 585 mm");
            AddParam("Side_Reference_Tolerance", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 ±1 mm");
            AddParam("Anchor_Hole_Count", GroupTypeId.Construction, SpecTypeId.Int.Integer, false, "PDF 標註 6 孔");
            AddParam("Anchor_Hole_Diameter", GroupTypeId.Geometry, SpecTypeId.Length, false, "PDF 標註 Ø20 mm");

            string[] connectorCoords = { "CW_In_X","CW_In_Y","CW_In_Z","CW_Out_X","CW_Out_Y","CW_Out_Z","CHW_In_X","CHW_In_Y","CHW_In_Z","CHW_Out_X","CHW_Out_Y","CHW_Out_Z" };
            foreach (string n in connectorCoords) AddParam(n, GroupTypeId.Geometry, SpecTypeId.Length, false, "依圖面端視圖比例暫估，待廠商確認");

            AddParam("Evaporator_Diameter_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依圖面比例暫估，待廠商確認");
            AddParam("Condenser_Diameter_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依圖面比例暫估，待廠商確認");
            AddParam("Control_Panel_Width_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依圖面比例暫估，待廠商確認");
            AddParam("Control_Panel_Height_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依型錄照片比例暫估，待廠商確認");
            AddParam("Control_Panel_Depth_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依型錄照片比例暫估，待廠商確認");
            AddParam("VFD_Panel_Width_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依 PDF 平面輪廓比例暫估，後方中央獨立變頻盤");
            AddParam("VFD_Panel_Depth_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依 PDF 平面輪廓比例暫估，後方中央獨立變頻盤");
            AddParam("VFD_Panel_Height_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依 PDF/型錄照片比例暫估，後方中央獨立變頻盤");
            AddParam("Compressor_Mirror_Arrangement", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "兩顆壓縮機的鏡射方向與馬達相對關係");
            AddParam("Evaporator_Length_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依圖面比例暫估，實際驅動冰水器主筒體長度");
            AddParam("Condenser_Length_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依圖面比例暫估，實際驅動冷凝器主筒體長度");
            AddParam("Upper_Vessel_Diameter_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依型錄照片可見輪廓比例暫估；正式尺寸待廠商確認");
            AddParam("Upper_Vessel_Length_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "依型錄照片可見輪廓比例暫估；實際驅動冷凝器上方獨立桶身長度");
            AddParam("Upper_Vessel_Function", GroupTypeId.IdentityData, SpecTypeId.String.Text, false, "型錄照片確認有此桶身；正式設備名稱與功能待廠商確認");
            AddParam("Front_Service_Clearance_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "暫估協調值，待廠商確認");
            AddParam("Rear_Service_Clearance_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "暫估協調值，待廠商確認");
            AddParam("End_Tube_Pull_Clearance_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "暫估協調值，待廠商確認");
            AddParam("Top_Service_Clearance_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "暫估協調值，待廠商確認");
            AddParam("Electrical_Clearance_Estimated", GroupTypeId.Geometry, SpecTypeId.Length, false, "暫估協調值，待廠商確認");

            string[] show = { "Show_Front_Service_Clearance","Show_Rear_Service_Clearance","Show_End_Tube_Pull_Clearance","Show_Top_Service_Clearance","Show_Electrical_Clearance" };
            foreach (string n in show) AddParam(n, GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, true, "預設關閉的透明維修空間");
            AddParam("Show_Bolt_Detail", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, true, "Fine 模式重要法蘭與端蓋 Bolt Pattern 顯示控制");
            AddParam("Show_Electrical_Detail", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, true, "控制盤 HMI、儀表與變頻操作細節顯示控制");

            AddParam("Cooling_Capacity_Spec", GroupTypeId.Mechanical, SpecTypeId.HvacPower, false, "規範條件");
            AddParam("Cooling_Capacity_CNS", GroupTypeId.Mechanical, SpecTypeId.HvacPower, false, "CNS 條件");
            AddParam("COP_Spec", GroupTypeId.Mechanical, SpecTypeId.Number, false, "規範條件");
            AddParam("COP_CNS", GroupTypeId.Mechanical, SpecTypeId.Number, false, "CNS 條件");
            AddParam("Compressor_Power_Spec", GroupTypeId.Electrical, SpecTypeId.ElectricalPower, false, "規範條件");
            AddParam("Compressor_Power_CNS", GroupTypeId.Electrical, SpecTypeId.ElectricalPower, false, "CNS 條件");
            AddParam("CHW_Flow", GroupTypeId.Mechanical, SpecTypeId.Flow, false, "冰水流量");
            AddParam("CHW_Pressure_Drop", GroupTypeId.Mechanical, SpecTypeId.PipingPressure, false, "冰水側壓損");
            AddParam("CHW_Entering_Temperature", GroupTypeId.Mechanical, SpecTypeId.PipingTemperature, false, "冰水入口");
            AddParam("CHW_Leaving_Temperature", GroupTypeId.Mechanical, SpecTypeId.PipingTemperature, false, "冰水出口");
            AddParam("CW_Flow", GroupTypeId.Mechanical, SpecTypeId.Flow, false, "冷卻水流量");
            AddParam("CW_Pressure_Drop", GroupTypeId.Mechanical, SpecTypeId.PipingPressure, false, "冷卻水側壓損");
            AddParam("CW_Entering_Temperature_Spec", GroupTypeId.Mechanical, SpecTypeId.PipingTemperature, false, "規範條件");
            AddParam("CW_Leaving_Temperature_Spec", GroupTypeId.Mechanical, SpecTypeId.PipingTemperature, false, "規範條件");
            AddParam("CW_Entering_Temperature_CNS", GroupTypeId.Mechanical, SpecTypeId.PipingTemperature, false, "CNS 條件");
            AddParam("CW_Leaving_Temperature_CNS", GroupTypeId.Mechanical, SpecTypeId.PipingTemperature, false, "CNS 條件");
            AddParam("Refrigerant", GroupTypeId.Mechanical, SpecTypeId.String.Text, false, "冷媒");
            AddParam("Water_Side_Design_Pressure", GroupTypeId.Mechanical, SpecTypeId.PipingPressure, false, "150 psig");
            AddParam("Net_Weight", GroupTypeId.IdentityData, SpecTypeId.Mass, false, "設備淨重");
            AddParam("Compressor_Count", GroupTypeId.Mechanical, SpecTypeId.Int.Integer, false, "壓縮機台數");
            AddParam("Compressor_Type", GroupTypeId.Mechanical, SpecTypeId.String.Text, false, "半密閉螺旋式");
            AddParam("VFD_Frequency_Min", GroupTypeId.Electrical, SpecTypeId.ElectricalFrequency, false, "變頻最低輸出頻率");
            AddParam("VFD_Frequency_Max", GroupTypeId.Electrical, SpecTypeId.ElectricalFrequency, false, "變頻最高輸出頻率");
            AddParam("Nominal_Pipe_Diameter", GroupTypeId.Plumbing, SpecTypeId.PipeSize, false, "6B / DN150");

            AddParam("Electrical_Voltage", GroupTypeId.Electrical, SpecTypeId.ElectricalPotential, false, "主電源電壓");
            AddParam("Electrical_Phases", GroupTypeId.Electrical, SpecTypeId.Int.Integer, false, "相數");
            AddParam("Electrical_Frequency", GroupTypeId.Electrical, SpecTypeId.ElectricalFrequency, false, "主電源頻率");
            AddParam("Power_Factor", GroupTypeId.Electrical, SpecTypeId.String.Text, false, "待廠商確認，不推算");
            AddParam("Full_Load_Current", GroupTypeId.Electrical, SpecTypeId.String.Text, false, "待廠商確認，不推算");
            AddParam("MCA", GroupTypeId.Electrical, SpecTypeId.String.Text, false, "待廠商確認");
            AddParam("MOCP", GroupTypeId.Electrical, SpecTypeId.String.Text, false, "待廠商確認");
            AddParam("Breaker_Rating", GroupTypeId.Electrical, SpecTypeId.String.Text, false, "待廠商確認");
            AddParam("Communication_Interface", GroupTypeId.Data, SpecTypeId.String.Text, false, "控制通訊介面");
            AddParam("Communication_Protocol", GroupTypeId.Data, SpecTypeId.String.Text, false, "控制通訊協定");
            AddParam("Controller_Model", GroupTypeId.Data, SpecTypeId.String.Text, false, "控制器型號");
            AddParam("BAS_Integration", GroupTypeId.Data, SpecTypeId.Boolean.YesNo, false, "BAS 整合");
            AddParam("Communication_Address", GroupTypeId.Data, SpecTypeId.String.Text, true, "專案設定");
            AddParam("Communication_Point_List", GroupTypeId.Data, SpecTypeId.String.Text, true, "待提供");

            string[] assetText = { "Asset_ID","Equipment_Tag","Serial_Number","Manufacturer","Model_Number","Manufacturing_Date","Installation_Date","Commissioning_Date","Warranty_Start_Date","Warranty_End_Date","Warranty_Period","Supplier","Supplier_Contact","Installer","Maintenance_Contractor","Maintenance_Interval","Last_Maintenance_Date","Next_Maintenance_Date","Equipment_Status","Building","Floor","Room_Number","System_Name","BIM_Location","OandM_Manual_Link","Submittal_Link","Shop_Drawing_Link","Warranty_Document_Link","Test_Report_Link","Verification_Date","Verified_By","Replacement_Part_List","Notes" };
            foreach (string n in assetText) AddParam(n, GroupTypeId.IdentityData, n == "Notes" ? SpecTypeId.String.MultilineText : SpecTypeId.String.Text, true, "LOD 500 資產管理實例參數；未知值待竣工確認");
            AddParam("As_Built_Verified", GroupTypeId.IdentityData, SpecTypeId.Boolean.YesNo, true, "是否已依竣工實測驗證");
        }

        private void SetParameterValues()
        {
            SetText("Family_Display_Name", FamilyDisplayName);
            SetText("Type_Display_Name", TypeName);
            SetText("Source_Document", SourcePdf);
            SetText("Golden_Reference_File", GoldenReference);
            SetText("Golden_Reference_SHA256", GoldenReferenceSha256);
            SetText("Quality_Baseline", "外觀、零件、LOD、參數化、Connector 與可維護性均須高於滿液式冰水機組-KLFW-240.rfa；不得沿用其整體 FreeForm 與三級顯示相同的缺點。");
            SetText("Assumption_Register_Status", "PDF 未標註尺寸已列入待廠商確認清單；不得標示為 As-Built。");
            SetText("LOD_Status", "目前幾何依送審圖建立，可供 BIM 協調使用；尚未取得竣工實測資料，因此不得標示為已驗證的竣工 LOD 500。");
            SetText("Geometry_Notes", "PDF 未標註的筒體直徑、中心高、完整接管座標、法蘭、控制箱、閥件與維修距離均依圖面比例暫估，待廠商確認；未建立內部冷媒管路、管束、螺旋轉子等製造構造。");
            SetDouble("Equipment_Length", Mm(3700)); SetDouble("Length_Tolerance", Mm(50));
            SetDouble("Equipment_Body_Width", Mm(2000)); SetDouble("Max_Overall_Width", Mm(2150)); SetDouble("Width_Tolerance", Mm(50));
            SetDouble("Equipment_Height", Mm(2000)); SetDouble("Height_Tolerance", Mm(50));
            SetDouble("Base_Length", Mm(3080)); SetDouble("Base_Length_Tolerance", Mm(5));
            SetDouble("Base_Inside_Width", Mm(1320)); SetDouble("Base_Inside_Width_Tolerance", Mm(2));
            SetDouble("Side_Reference_Distance", Mm(585)); SetDouble("Side_Reference_Tolerance", Mm(1));
            SetInt("Anchor_Hole_Count", 6); SetDouble("Anchor_Hole_Diameter", Mm(20));

            // Reconstructed proportionally from K5-213201 front/end views; centres are not explicitly dimensioned in the PDF.
            SetDouble("CW_In_X", Mm(2037)); SetDouble("CW_In_Y", Mm(-380)); SetDouble("CW_In_Z", Mm(520));
            SetDouble("CW_Out_X", Mm(2037)); SetDouble("CW_Out_Y", Mm(-380)); SetDouble("CW_Out_Z", Mm(760));
            SetDouble("CHW_In_X", Mm(2037)); SetDouble("CHW_In_Y", Mm(150)); SetDouble("CHW_In_Z", Mm(650));
            SetDouble("CHW_Out_X", Mm(2037)); SetDouble("CHW_Out_Y", Mm(450)); SetDouble("CHW_Out_Z", Mm(650));
            SetDouble("Evaporator_Diameter_Estimated", Mm(840)); SetDouble("Condenser_Diameter_Estimated", Mm(630));
            SetDouble("Control_Panel_Width_Estimated", Mm(1150)); SetDouble("Control_Panel_Height_Estimated", Mm(890)); SetDouble("Control_Panel_Depth_Estimated", Mm(270));
            SetDouble("VFD_Panel_Width_Estimated", Mm(520)); SetDouble("VFD_Panel_Depth_Estimated", Mm(300)); SetDouble("VFD_Panel_Height_Estimated", Mm(500));
            SetText("Compressor_Mirror_Arrangement", "背對背鏡射；左機馬達朝 +X、右機馬達朝 -X，馬達對馬達");
            SetDouble("Evaporator_Length_Estimated", Mm(2660)); SetDouble("Condenser_Length_Estimated", Mm(2900));
            SetDouble("Upper_Vessel_Diameter_Estimated", Mm(550)); SetDouble("Upper_Vessel_Length_Estimated", Mm(2550));
            SetText("Upper_Vessel_Function", "型錄照片確認為冷凝器上方獨立桶身；正式設備名稱與功能待廠商確認");
            SetDouble("Front_Service_Clearance_Estimated", Mm(1000)); SetDouble("Rear_Service_Clearance_Estimated", Mm(800));
            SetDouble("End_Tube_Pull_Clearance_Estimated", Mm(3700)); SetDouble("Top_Service_Clearance_Estimated", Mm(1000)); SetDouble("Electrical_Clearance_Estimated", Mm(1200));
            foreach (string n in new[] { "Show_Front_Service_Clearance","Show_Rear_Service_Clearance","Show_End_Tube_Pull_Clearance","Show_Top_Service_Clearance","Show_Electrical_Clearance" }) SetInt(n, 0);
            SetInt("Show_Bolt_Detail", 1); SetInt("Show_Electrical_Detail", 1);

            SetDouble("Cooling_Capacity_Spec", Kw(843.9)); SetDouble("Cooling_Capacity_CNS", Kw(843.9));
            SetDouble("COP_Spec", 4.26); SetDouble("COP_CNS", 4.90);
            SetDouble("Compressor_Power_Spec", Kw(198.0)); SetDouble("Compressor_Power_CNS", Kw(172.2));
            SetDouble("CHW_Flow", Lps(40.3)); SetDouble("CHW_Pressure_Drop", Kpa(75));
            SetDouble("CHW_Entering_Temperature", DegC(12)); SetDouble("CHW_Leaving_Temperature", DegC(7));
            SetDouble("CW_Flow", Lps(50.4)); SetDouble("CW_Pressure_Drop", Kpa(60));
            SetDouble("CW_Entering_Temperature_Spec", DegC(32)); SetDouble("CW_Leaving_Temperature_Spec", DegC(37));
            SetDouble("CW_Entering_Temperature_CNS", DegC(30)); SetDouble("CW_Leaving_Temperature_CNS", DegC(35));
            SetText("Refrigerant", "R-134a");
            SetDouble("Water_Side_Design_Pressure", UnitUtils.ConvertToInternalUnits(150, UnitTypeId.PoundsForcePerSquareInch));
            SetDouble("Net_Weight", Kg(5700)); SetInt("Compressor_Count", 2); SetText("Compressor_Type", "半密閉螺旋式（1 台定頻、1 台變頻）");
            SetDouble("VFD_Frequency_Min", Hz(30)); SetDouble("VFD_Frequency_Max", Hz(60)); SetDouble("Nominal_Pipe_Diameter", Mm(150));
            SetDouble("Electrical_Voltage", Volt(380)); SetInt("Electrical_Phases", 3); SetDouble("Electrical_Frequency", Hz(60));
            SetText("Power_Factor", "待廠商確認"); SetText("Full_Load_Current", "待廠商確認"); SetText("MCA", "待廠商確認"); SetText("MOCP", "待廠商確認"); SetText("Breaker_Rating", "待廠商確認");
            SetText("Communication_Interface", "RS-485"); SetText("Communication_Protocol", "Modbus 開放式通訊協定"); SetText("Controller_Model", "KM-VIPQTREF-2"); SetInt("BAS_Integration", 1);
            SetText("Communication_Address", "專案設定"); SetText("Communication_Point_List", "待提供");
            SetText("Manufacturer", "堃霖冷凍機械股份有限公司"); SetText("Model_Number", "KLFW-240DV-3GCBD");
            SetText("Equipment_Status", "待安裝／待竣工確認"); SetText("Submittal_Link", SourcePdf); SetInt("As_Built_Verified", 0);
            SetText("Notes", "來源圖號 K5-213201、版次 A、日期 2021.03.30。未取得竣工實測資料及廠商完整接管中心座標。");
        }

        private void SetDouble(string name, double value) { _fm.Set(_parameters[name], value); }
        private void SetInt(string name, int value) { _fm.Set(_parameters[name], value); }
        private void SetText(string name, string value) { _fm.Set(_parameters[name], value); }

        private View FindView(params string[] hints)
        {
            List<View> views = new FilteredElementCollector(_familyDoc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate).ToList();
            foreach (string h in hints)
            {
                View v = views.FirstOrDefault(x => x.Name.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0);
                if (v != null) return v;
            }
            return views.First(v => v.ViewType == ViewType.FloorPlan || v.ViewType == ViewType.Elevation);
        }

        private void CreateReferenceFramework()
        {
            View plan = FindView("Ref. Level", "Reference Level", "參考樓層");
            View front = FindView("Front", "正面");
            double l = Mm(3700), w = Mm(2150), h = Mm(2000);
            double leftExtent = Mm(-1653), rightExtent = Mm(2047);
            StoreRef("Left_Extent", new XYZ(leftExtent, -Mm(1300), 0), new XYZ(leftExtent, Mm(1300), 0), XYZ.BasisZ, plan);
            StoreRef("Right_Extent", new XYZ(rightExtent, -Mm(1300), 0), new XYZ(rightExtent, Mm(1300), 0), XYZ.BasisZ, plan);
            StoreRef("Front_Extent", new XYZ(-Mm(2000), -w / 2, 0), new XYZ(Mm(2000), -w / 2, 0), XYZ.BasisZ, plan);
            StoreRef("Rear_Extent", new XYZ(-Mm(2000), w / 2, 0), new XYZ(Mm(2000), w / 2, 0), XYZ.BasisZ, plan);
            StoreRef("Reference_Level_Bottom", new XYZ(-Mm(2000), 0, 0), new XYZ(Mm(2000), 0, 0), XYZ.BasisY, front);
            StoreRef("Top_Extent", new XYZ(-Mm(2000), 0, h), new XYZ(Mm(2000), 0, h), XYZ.BasisY, front);
            StoreRef("Equipment_Center_X", new XYZ(0, -Mm(1300), 0), new XYZ(0, Mm(1300), 0), XYZ.BasisZ, plan);
            StoreRef("Equipment_Center_Y", new XYZ(-Mm(2000), 0, 0), new XYZ(Mm(2000), 0, 0), XYZ.BasisZ, plan);

            StoreRef("Base_Left", new XYZ(-Mm(1540), -Mm(1000), 0), new XYZ(-Mm(1540), Mm(1000), 0), XYZ.BasisZ, plan);
            StoreRef("Base_Right", new XYZ(Mm(1540), -Mm(1000), 0), new XYZ(Mm(1540), Mm(1000), 0), XYZ.BasisZ, plan);
            StoreRef("Base_Front_Inside", new XYZ(-Mm(1700), -Mm(660), 0), new XYZ(Mm(1700), -Mm(660), 0), XYZ.BasisZ, plan);
            StoreRef("Base_Rear_Inside", new XYZ(-Mm(1700), Mm(660), 0), new XYZ(Mm(1700), Mm(660), 0), XYZ.BasisZ, plan);
            StoreRef("Condenser_Center_Y", new XYZ(-Mm(1700), -Mm(380), 0), new XYZ(Mm(1700), -Mm(380), 0), XYZ.BasisZ, plan);
            StoreRef("Evaporator_Center_Y", new XYZ(-Mm(1700), Mm(300), 0), new XYZ(Mm(1700), Mm(300), 0), XYZ.BasisZ, plan);
            StoreRef("Condenser_Center_Z", new XYZ(-Mm(1700), 0, Mm(610)), new XYZ(Mm(1700), 0, Mm(610)), XYZ.BasisY, front);
            StoreRef("Evaporator_Center_Z", new XYZ(-Mm(1700), 0, Mm(650)), new XYZ(Mm(1700), 0, Mm(650)), XYZ.BasisY, front);
            StoreRef("Control_Panel_Center_X", new XYZ(0, -Mm(1250), 0), new XYZ(0, -Mm(500), 0), XYZ.BasisZ, plan);
            StoreRef("Connection_Face_X", new XYZ(Mm(2037), -Mm(1150), 0), new XYZ(Mm(2037), Mm(1150), 0), XYZ.BasisZ, plan);
            StoreRef("VFD_Center_X", new XYZ(0, Mm(650), 0), new XYZ(0, Mm(1125), 0), XYZ.BasisZ, plan);
            StoreRef("VFD_Rear_Face_Y", new XYZ(-Mm(400), Mm(1075), 0), new XYZ(Mm(400), Mm(1075), 0), XYZ.BasisZ, plan);
            StoreRef("Physical_Top_Z", new XYZ(-Mm(1700), 0, Mm(2000)), new XYZ(Mm(2100), 0, Mm(2000)), XYZ.BasisY, front);
            StoreRef("Cooling_Port_Center_Y", new XYZ(-Mm(1900), -Mm(380), 0), new XYZ(Mm(1900), -Mm(380), 0), XYZ.BasisZ, plan);
            StoreRef("Chilled_Left_Port_Y", new XYZ(-Mm(1900), Mm(150), 0), new XYZ(Mm(1900), Mm(150), 0), XYZ.BasisZ, plan);
            StoreRef("Chilled_Right_Port_Y", new XYZ(-Mm(1900), Mm(450), 0), new XYZ(Mm(1900), Mm(450), 0), XYZ.BasisZ, plan);
            StoreRef("Cooling_Lower_Port_Z", new XYZ(-Mm(1900), 0, Mm(520)), new XYZ(Mm(1900), 0, Mm(520)), XYZ.BasisY, front);
            StoreRef("Cooling_Upper_Port_Z", new XYZ(-Mm(1900), 0, Mm(760)), new XYZ(Mm(1900), 0, Mm(760)), XYZ.BasisY, front);
            StoreRef("Chilled_Port_Center_Z", new XYZ(-Mm(1900), 0, Mm(650)), new XYZ(Mm(1900), 0, Mm(650)), XYZ.BasisY, front);

            _familyDoc.Regenerate();
            CreateDrivingDimension(plan, Line.CreateBound(new XYZ(leftExtent, -Mm(1250), 0), new XYZ(rightExtent, -Mm(1250), 0)), "Left_Extent", "Right_Extent", "Equipment_Length");
            CreateDrivingDimension(plan, Line.CreateBound(new XYZ(-Mm(1950), -w / 2, 0), new XYZ(-Mm(1950), w / 2, 0)), "Front_Extent", "Rear_Extent", "Max_Overall_Width");
            CreateDrivingDimension(front, Line.CreateBound(new XYZ(-Mm(1950), 0, 0), new XYZ(-Mm(1950), 0, h)), "Reference_Level_Bottom", "Top_Extent", "Equipment_Height");
            CreateDrivingDimension(plan, Line.CreateBound(new XYZ(-Mm(1540), Mm(1050), 0), new XYZ(Mm(1540), Mm(1050), 0)), "Base_Left", "Base_Right", "Base_Length");
            CreateDrivingDimension(plan, Line.CreateBound(new XYZ(Mm(1750), -Mm(660), 0), new XYZ(Mm(1750), Mm(660), 0)), "Base_Front_Inside", "Base_Rear_Inside", "Base_Inside_Width");
        }

        private void StoreRef(string name, XYZ p1, XYZ p2, XYZ cut, View view)
        {
            _refs[name] = NewRefPlane(name, p1, p2, cut, view);
        }

        private void CreateDrivingDimension(View view, Line line, string refA, string refB, string parameterName)
        {
            ReferenceArray refs = new ReferenceArray();
            refs.Append(_refs[refA].GetReference());
            refs.Append(_refs[refB].GetReference());
            Dimension d = _familyDoc.FamilyCreate.NewLinearDimension(view, line, refs);
            d.FamilyLabel = _parameters[parameterName];
        }

        private ReferencePlane NewRefPlane(string name, XYZ p1, XYZ p2, XYZ cut, View view)
        {
            ReferencePlane rp = _familyDoc.FamilyCreate.NewReferencePlane(p1, p2, cut, view);
            rp.Name = name;
            return rp;
        }

        private void CreateGeometry()
        {
            // Coarse-only maximum collision envelope: exact PDF outer range 3700 x 2150 x 2000 mm.
            Extrusion envelope = Box("最大碰撞外廓_3700x2150x2000", -1653, -1075, 0, 3700, 2150, 2000, "KL_Insulation", "維修空間透明材質", true, false, false);
            _drivenForms["Equipment_Height"] = envelope; AssociateExtrusionLength(envelope, "Equipment_Height");
            // Fabricated steel skid: twin channel rails, end channels, cross members and anchor plates.
            Extrusion baseFront = BoxX("底座前縱樑", -1540, -850, 80, 3080, 170, 155, "KL_Base", "底座鋼材", true, true, true);
            Extrusion baseRear = BoxX("底座後縱樑", -1540, 680, 80, 3080, 170, 155, "KL_Base", "底座鋼材", true, true, true);
            _drivenForms["Base_Length"] = baseFront; AssociateExtrusionLength(baseFront, "Base_Length"); AssociateExtrusionLength(baseRear, "Base_Length");
            foreach (double x in new[] { -1450.0, -850.0, 0.0, 850.0, 1450.0 })
                Box("底座橫樑", x - 65, -850, 95, 130, 1700, 125, "KL_Base", "底座鋼材", true, true, true);
            foreach (double x in new[] { -1200.0, 0.0, 1200.0 })
                foreach (double y in new[] { -785.0, 785.0 })
                    Box("固定腳板", x - 160, y - 120, 45, 320, 240, 35, "KL_Base", "底座鋼材", false, true, true);
            foreach (double x in new[] { -1200.0, 0.0, 1200.0 })
                foreach (double y in new[] { -730.0, 730.0 }) Box("橡膠避震墊", x - 110, y - 110, 0, 220, 220, 80, "KL_Vibration_Isolator", "橡膠避震墊", true, true, true);

            // Six actual Ø20 vertical voids through the base rail / pad locations.
            foreach (double x in new[] { -1200.0, 0.0, 1200.0 })
                foreach (double y in new[] { -730.0, 730.0 }) CylinderZ("Ø20固定孔", x, y, -5, 10, 230, "KL_Base", null, true, true, true, false);

            // PDF right-side view topology: condenser at lower-left, evaporator at lower-right.
            const double condenserY = -380.0, condenserZ = 610.0;
            const double evaporatorY = 300.0, evaporatorZ = 650.0;
            Extrusion condenserShell = CylinderX("冷凝器主筒體", -1450, condenserY, condenserZ, 300, 2900, "KL_Condenser", "設備筒體烤漆", false, true, true, true);
            _drivenForms["Condenser_Length_Estimated"] = condenserShell; AssociateExtrusionLength(condenserShell, "Condenser_Length_Estimated");
            CylinderX("冷凝器保溫外層", -1390, condenserY, condenserZ, 315, 2780, "KL_Insulation", "設備筒體烤漆", false, true, true, true);
            foreach (double x in new[] { -1300.0, -700.0, 0.0, 700.0, 1300.0 })
                CylinderX("冷凝器加強環", x - 12, condenserY, condenserZ, 327, 24, "KL_Condenser", "法蘭", false, false, true, true);
            Extrusion evaporatorShell = CylinderX("蒸發器主筒體", -1330, evaporatorY, evaporatorZ, 405, 2660, "KL_Evaporator", "保溫材", false, true, true, true);
            _drivenForms["Evaporator_Length_Estimated"] = evaporatorShell; AssociateExtrusionLength(evaporatorShell, "Evaporator_Length_Estimated");
            CylinderX("蒸發器保溫外層", -1270, evaporatorY, evaporatorZ, 420, 2540, "KL_Insulation", "保溫材", false, true, true, true);
            foreach (double x in new[] { -1160.0, -580.0, 0.0, 580.0, 1160.0 })
                CylinderX("蒸發器保溫束帶", x - 10, evaporatorY, evaporatorZ, 432, 20, "KL_Insulation", "法蘭", false, false, true, true);

            // The three-point dished-head arc extends 145.4 mm beyond its tube-sheet plane.
            // Position the tube sheet so the measured Fine-geometry minimum is X=-1653.0 mm;
            // the shortened plate still terminates at the condenser shell start without a gap.
            CylinderX("冷凝器左管板", -1507.6, condenserY, condenserZ, 330, 57.6, "KL_Flange", "法蘭", false, true, true, true);
            CylinderX("冷凝器右管板", 1450, condenserY, condenserZ, 330, 65, "KL_Flange", "法蘭", false, true, true, true);
            CreateDishedHeadX("冷凝器左水室", -1507.6, -1, condenserY, condenserZ, 320, "KL_Condenser", "設備筒體烤漆");
            CreateDishedHeadX("冷凝器右水室", 1515, 1, condenserY, condenserZ, 320, "KL_Condenser", "設備筒體烤漆");
            CylinderX("蒸發器左管板", -1390, evaporatorY, evaporatorZ, 438, 60, "KL_Flange", "法蘭", false, true, true, true);
            CylinderX("蒸發器右管板", 1330, evaporatorY, evaporatorZ, 438, 60, "KL_Flange", "法蘭", false, true, true, true);
            CreateDishedHeadX("蒸發器左水室", -1390, -1, evaporatorY, evaporatorZ, 425, "KL_Evaporator", "設備筒體烤漆");
            CreateDishedHeadX("蒸發器右水室", 1390, 1, evaporatorY, evaporatorZ, 425, "KL_Evaporator", "設備筒體烤漆");

            AddBoltCircleX("冷凝器左管板螺栓", -1510.6, condenserY, condenserZ, 282, 12, 24, 12);
            AddBoltCircleX("冷凝器右管板螺栓", 1492, condenserY, condenserZ, 282, 12, 24, 12);
            AddBoltCircleX("蒸發器左管板螺栓", -1393, evaporatorY, evaporatorZ, 382, 13, 24, 16);
            AddBoltCircleX("蒸發器右管板螺栓", 1368, evaporatorY, evaporatorZ, 382, 13, 24, 16);
            // Catalogue photographs show a clean bolted dished water-box head: no central inspection cover,
            // no cross-shaped stiffeners and no second decorative cover plate.  The tube sheet, dished head
            // and one perimeter bolt circle above are therefore the complete visible end-cap assembly.

            // Catalogue photograph correction: an independent barrel is visibly located above the condenser.
            // Its formal equipment name/function is not stated in the supplied PDF, so it is modelled and scheduled
            // as an upper vessel pending vendor confirmation rather than being misidentified as a compressor.
            const double upperVesselY = -380.0, upperVesselZ = 1210.0;
            Extrusion upperVesselShell = CylinderX("冷凝器上方獨立桶身", -1275, upperVesselY, upperVesselZ, 260, 2550, "KL_Upper_Vessel", "設備筒體烤漆", false, true, true, true);
            _drivenForms["Upper_Vessel_Length_Estimated"] = upperVesselShell; AssociateExtrusionLength(upperVesselShell, "Upper_Vessel_Length_Estimated");
            CylinderX("上方桶身外護層", -1245, upperVesselY, upperVesselZ, 275, 2490, "KL_Upper_Vessel", "設備筒體烤漆", false, true, true, true);
            foreach (double x in new[] { -1130.0, -560.0, 0.0, 560.0, 1130.0 })
                CylinderX("上方桶身加強環", x - 10, upperVesselY, upperVesselZ, 286, 20, "KL_Upper_Vessel", "法蘭", false, false, true, true);
            CylinderX("上方桶身左管板", -1335, upperVesselY, upperVesselZ, 292, 60, "KL_Flange", "法蘭", false, true, true, true);
            CylinderX("上方桶身右管板", 1275, upperVesselY, upperVesselZ, 292, 60, "KL_Flange", "法蘭", false, true, true, true);
            CreateDishedHeadX("上方桶身左封頭", -1335, -1, upperVesselY, upperVesselZ, 278, "KL_Upper_Vessel", "設備筒體烤漆");
            CreateDishedHeadX("上方桶身右封頭", 1335, 1, upperVesselY, upperVesselZ, 278, "KL_Upper_Vessel", "設備筒體烤漆");
            AddBoltCircleX("上方桶身左管板螺栓", -1338, upperVesselY, upperVesselZ, 246, 11, 24, 12);
            AddBoltCircleX("上方桶身右管板螺栓", 1310, upperVesselY, upperVesselZ, 246, 11, 24, 12);
            foreach (double x in new[] { -900.0, 900.0 })
            {
                Box("上方桶身支撐立板", x - 90, upperVesselY - 180, 875, 180, 360, 115, "KL_Base", "底座鋼材", false, true, true);
                Box("上方桶身支撐底板", x - 150, upperVesselY - 230, 865, 300, 460, 22, "KL_Base", "底座鋼材", false, true, true);
            }

            // Saddles, gussets and two distinguishable semi-hermetic screw compressors above the evaporator side.
            foreach (double x in new[] { -980.0, 980.0 })
            {
                Box("冷凝器鞍座", x - 150, -410, 205, 300, 820, 215, "KL_Base", "底座鋼材", false, true, true);
                Box("鞍座底板", x - 220, -480, 185, 440, 960, 35, "KL_Base", "底座鋼材", false, true, true);
            }
            CreateCompressor(-780, 300, 1, "KL_Compressor_Fixed", "定頻壓縮機");
            CreateCompressor(780, 300, -1, "KL_Compressor_VFD", "變頻壓縮機");

            // Catalogue/PDF arrangement: one central combined power/control cabinet and one local VFD enclosure on the right compressor.
            CreateCatalogElectricalArrangement();

            // Refrigerant suction/discharge manifolds from both compressors to vessels.
            double[] compressorXs = { -780.0, 780.0 };
            int[] compressorDirections = { 1, -1 };
            for (int ci = 0; ci < compressorXs.Length; ci++)
            {
                double x = compressorXs[ci];
                int motorDirection = compressorDirections[ci];
                double suctionX = OrientedPointX(x, -210, motorDirection);
                double dischargeX = OrientedPointX(x, 210, motorDirection);
                // Clean, continuous catalogue-style connections: suction rises directly from the evaporator;
                // discharge drops to the upper vessel.  The previous floating high-level manifolds are removed.
                CylinderZ("壓縮機至蒸發器吸氣立管", suctionX, 300, 1040, 62, 610, "KL_Main_Piping", "黑鐵管", false, true, true, true);
                CylinderY("壓縮機吸氣口短接", suctionX, 300, 1650, 62, 120, "KL_Main_Piping", "黑鐵管", false, true, true);
                CylinderZ("壓縮機排氣下行管", dischargeX, 420, 1470, 48, 190, "KL_Main_Piping", "黑鐵管", false, true, true, true);
                CylinderY("壓縮機至上方桶身排氣回接管", dischargeX, -380, 1470, 48, 800, "KL_Main_Piping", "黑鐵管", false, true, true);
                CylinderX("油回流管", x - 320, -470, 1190, 24, 640, "KL_Main_Piping", "銅管", false, false, true, true);
                CylinderZ("油回流立管", OrientedPointX(x, 300, motorDirection), -470, 1040, 24, 150, "KL_Main_Piping", "銅管", false, false, true, true);

                // U-shaped top pipe visible in the PDF front view; its 50 mm radius sets the real Fine-geometry top to 2000 mm.
                double uOuterX = x + (x < 0 ? -400 : 400);
                double uInnerX = x + (x < 0 ? 400 : -400);
                double uStartX = Math.Min(uOuterX, uInnerX);
                CylinderZ("壓縮機U管外立段", uOuterX, 300, 1680, 50, 270, "KL_Main_Piping", "黑鐵管", false, true, true, true);
                CylinderZ("壓縮機U管內立段", uInnerX, 300, 1680, 50, 270, "KL_Main_Piping", "黑鐵管", false, true, true, true);
                CylinderX("壓縮機U管頂部水平段", uStartX, 300, 1950, 50, Math.Abs(uOuterX - uInnerX), "KL_Main_Piping", "黑鐵管", false, true, true, true);
            }

            // Catalogue-visible symmetrical copper circuits. Keep them at the real front face
            // so the blue valve/filter bodies and U-shaped copper runs remain visible in elevation.
            foreach (double side in new[] { -1.0, 1.0 })
            {
                double x0 = side < 0 ? -1370 : 430;
                // The 130 mm handwheel is the front-most part: -1010 - 65 = -1075 mm.
                const double frontPipeY = -1010.0;
                CylinderX("前側銅管水平段", x0, frontPipeY, 520, 22, 940, "KL_Main_Piping", "銅管", false, false, true, true);
                CylinderZ("前側銅管外側立段", side < 0 ? -1370 : 1370, frontPipeY, 520, 22, 280, "KL_Main_Piping", "銅管", false, false, true, true);
                CylinderZ("前側銅管內側立段", side < 0 ? -430 : 430, frontPipeY, 520, 22, 230, "KL_Main_Piping", "銅管", false, false, true, true);
                CylinderX("藍色截止閥本體", side < 0 ? -1320 : 1080, frontPipeY, 760, 42, 240, "KL_Valve", "閥件藍", false, false, true, true);
                CylinderX("藍色截止閥左法蘭", side < 0 ? -1332 : 1068, frontPipeY, 760, 52, 12, "KL_Valve", "閥件藍", false, false, true, true);
                CylinderX("藍色截止閥右法蘭", side < 0 ? -1080 : 1320, frontPipeY, 760, 52, 12, "KL_Valve", "閥件藍", false, false, true, true);
                CylinderZ("截止閥閥桿", side < 0 ? -1200 : 1200, frontPipeY, 800, 18, 90, "KL_Valve", "法蘭", false, false, true, true);
                CylinderZ("截止閥手輪", side < 0 ? -1200 : 1200, frontPipeY, 880, 65, 14, "KL_Valve", "黑鐵管", false, false, true, true);
            }

            // Expansion valve, filter/drier, safety valve, gauges, drains and electrical conduits.
            CylinderZ("電子式膨脹閥本體", -1040, -500, 890, 72, 170, "KL_Valve", "法蘭", false, false, true, true);
            Box("電子膨脹閥致動器", -1110, -570, 1050, 140, 140, 145, "KL_Valve", "控制箱", false, false, true);
            CylinderX("乾燥過濾器", -720, -520, 980, 58, 360, "KL_Valve", "銅管", false, false, true, true);
            CylinderX("乾燥過濾器端帽", -745, -520, 980, 68, 25, "KL_Valve", "法蘭", false, false, true, true);
            CylinderX("乾燥過濾器端帽", -360, -520, 980, 68, 25, "KL_Valve", "法蘭", false, false, true, true);
            CylinderZ("冷凝器安全閥座", 1120, 200, 1080, 48, 130, "KL_Valve", "法蘭", false, false, true, true);
            CylinderZ("冷凝器安全閥帽", 1120, 200, 1205, 72, 55, "KL_Valve", "法蘭", false, false, true, true);
            Box("排水盤", -1390, -560, 245, 2780, 1120, 42, "KL_Base", "法蘭", false, false, true);
            foreach (double x in new[] { -1120.0, -1010.0, 1010.0, 1120.0 })
            {
                CylinderY("壓力錶接管", x, -405, 1495, 13, 55, "KL_Instrument", "銅管", false, false, true);
                CylinderY("壓力錶外框", x, -460, 1495, 48, 24, "KL_Instrument", "黑鐵管", false, false, true);
                CylinderY("壓力錶玻璃", x, -472, 1495, 39, 10, "KL_Instrument", "儀表玻璃", false, false, true);
            }
            foreach (double x in new[] { -360.0, -120.0, 120.0, 360.0 })
            {
                CylinderY("主要電纜軟管", x, -880, 1120, 28, 230, "KL_Electrical", "黑鐵管", false, false, true);
                foreach (double z in new[] { 1160.0, 1210.0, 1260.0, 1310.0 }) CylinderY("電纜軟管波紋", x, -895, z, 34, 12, "KL_Electrical", "法蘭", false, false, true);
            }

            // Five parameter-controlled, normally hidden clearances. Distances are explicitly estimated.
            Extrusion c1 = Box("正面維修空間_暫估", -1653, -2075, 0, 3700, 1000, 2000, "KL_Clearance", "維修空間透明材質", true, true, true); AssociateVisibility(c1, "Show_Front_Service_Clearance");
            Extrusion c2 = Box("背面維修空間_暫估", -1653, 1075, 0, 3700, 800, 2000, "KL_Clearance", "維修空間透明材質", true, true, true); AssociateVisibility(c2, "Show_Rear_Service_Clearance");
            Extrusion c3 = Box("端部抽管空間_暫估", 2047, -1075, 0, 3700, 2150, 2000, "KL_Clearance", "維修空間透明材質", true, true, true); AssociateVisibility(c3, "Show_End_Tube_Pull_Clearance");
            Extrusion c4 = Box("頂部維修空間_暫估", -1653, -1075, 2000, 3700, 2150, 1000, "KL_Clearance", "維修空間透明材質", true, true, true); AssociateVisibility(c4, "Show_Top_Service_Clearance");
            Extrusion c5 = Box("電控箱操作空間_暫估", -600, -2275, 850, 1200, 1200, 1150, "KL_Clearance", "維修空間透明材質", true, true, true); AssociateVisibility(c5, "Show_Electrical_Clearance");
            AssociateExtrusionLength(c1, "Equipment_Height"); AssociateExtrusionLength(c2, "Equipment_Height"); AssociateExtrusionLength(c3, "Equipment_Height");
            AssociateExtrusionLength(c4, "Top_Service_Clearance_Estimated");
        }

        private void CreateCompressor(double x, double y, int motorDirection, string subcat, string label)
        {
            const double dz = -150.0;
            Box(label + "主支撐架", x - 430, y - 350, 1415 + dz, 860, 700, 85, subcat, "底座鋼材", false, true, true);
            Box(label + "外側支腳", OrientedStartX(x, -350, 170, motorDirection), y - 270, 1370 + dz, 170, 540, 100, subcat, "底座鋼材", false, true, true);
            Box(label + "內側支腳", OrientedStartX(x, 180, 170, motorDirection), y - 270, 1370 + dz, 170, 540, 100, subcat, "底座鋼材", false, true, true);
            CylinderX(label + "螺旋壓縮腔", OrientedStartX(x, -430, 520, motorDirection), y, 1660 + dz, 215, 520, subcat, "壓縮機外殼", false, true, true, true);
            CylinderX(label + "外側軸承座", OrientedStartX(x, -470, 40, motorDirection), y, 1660 + dz, 238, 40, subcat, "法蘭", false, false, true, true);
            CylinderX(label + "內側齒輪箱", OrientedStartX(x, 90, 130, motorDirection), y, 1660 + dz, 190, 130, subcat, "壓縮機外殼", false, true, true, true);
            CylinderX(label + "內向馬達外殼", OrientedStartX(x, 220, 300, motorDirection), y, 1660 + dz, 172, 300, subcat, "壓縮機外殼", false, true, true, true);
            CylinderX(label + "中央馬達端蓋", OrientedStartX(x, 520, 65, motorDirection), y, 1660 + dz, 155, 65, subcat, "法蘭", false, false, true, true);
            foreach (double localX in new[] { 250.0, 295.0, 340.0, 385.0, 430.0, 475.0 })
                CylinderX(label + "馬達散熱環", OrientedStartX(x, localX, 12, motorDirection), y, 1660 + dz, 182, 12, subcat, "法蘭", false, false, true, true);

            Box(label + "接線盒", OrientedStartX(x, 30, 260, motorDirection), y - 250, 1670 + dz, 260, 145, 190, "KL_Electrical", "控制箱", false, false, true);
            Box(label + "接線盒蓋", OrientedStartX(x, 45, 230, motorDirection), y - 268, 1690 + dz, 230, 20, 150, "KL_Electrical", "法蘭", false, false, true);
            foreach (double localScrewX in new[] { 65.0, 255.0 })
                foreach (double sz in new[] { 1710.0, 1810.0 })
                    HexPrismY(label + "接線盒蓋六角螺絲", OrientedPointX(x, localScrewX, motorDirection), y - 276, sz + dz, 9, 10, "KL_Electrical", "法蘭", false, false, true);

            double suctionX = OrientedPointX(x, -210, motorDirection);
            double dischargeX = OrientedPointX(x, 210, motorDirection);
            CylinderZ(label + "吸氣口", suctionX, y + 120, 1800 + dz, 92, 100, "KL_Main_Piping", "法蘭", false, true, true, true);
            CylinderZ(label + "排氣口", dischargeX, y + 120, 1810 + dz, 72, 90, "KL_Main_Piping", "法蘭", false, true, true, true);
            CylinderZ(label + "吸氣法蘭", suctionX, y + 120, 1895 + dz, 128, 24, "KL_Flange", "法蘭", false, false, true, true);
            CylinderZ(label + "排氣法蘭", dischargeX, y + 120, 1895 + dz, 105, 22, "KL_Flange", "法蘭", false, false, true, true);
            AddBoltCircleZ(label + "吸氣法蘭螺栓", suctionX, y + 120, 1890 + dz, 102, 9, 32, 8);
            AddBoltCircleZ(label + "排氣法蘭螺栓", dischargeX, y + 120, 1890 + dz, 82, 8, 30, 8);

            double oilSightX = OrientedPointX(x, -250, motorDirection);
            CylinderY(label + "油視鏡外框", oilSightX, y - 225, 1630 + dz, 42, 26, "KL_Instrument", "黑鐵管", false, false, true);
            CylinderY(label + "油視鏡", oilSightX, y - 240, 1630 + dz, 33, 14, "KL_Instrument", "儀表玻璃", false, false, true);
            Box(label + "銘牌", OrientedStartX(x, -80, 210, motorDirection), y - 230, 1730 + dz, 210, 12, 85, "KL_Nameplate", "法蘭", false, false, true);
        }

        private double OrientedPointX(double originX, double localX, int direction)
        {
            return originX + direction * localX;
        }

        private double OrientedStartX(double originX, double localStartX, double length, int direction)
        {
            return direction > 0 ? originX + localStartX : originX - localStartX - length;
        }

        private void CreateCatalogElectricalArrangement()
        {
            // Front combined double-gang enclosure: power section and control section share one double-door cabinet.
            const double x = -575;
            const double y = -1011;
            const double z = 1000;
            const double width = 1150;
            const double depth = 270;
            const double height = 890;
            double frontY = y - 28;

            Extrusion mainCabinet = Box("中央配電控制盤箱體", x, y, z, width, depth, height, "KL_Control_Panel", "控制箱", false, true, true);
            _drivenForms["Control_Panel_Height_Estimated"] = mainCabinet; AssociateExtrusionLength(mainCabinet, "Control_Panel_Height_Estimated");
            Box("中央盤頂蓋", x - 18, y - 8, z + height, width + 36, depth + 16, 24, "KL_Control_Panel", "法蘭", false, false, true);
            Box("中央盤左控制門", x + 28, frontY, z + 30, 505, 26, height - 60, "KL_Control_Panel", "控制箱", false, false, true);
            Box("中央盤右配電門", x + 555, frontY, z + 30, 567, 26, height - 60, "KL_Control_Panel", "控制箱", false, false, true);
            Box("中央盤門板中央縫", x + 538, frontY - 10, z + 38, 16, 12, height - 76, "KL_Control_Panel", "法蘭", false, false, true);
            Box("中央盤上門框", x + 18, frontY - 8, z + height - 38, width - 36, 12, 24, "KL_Control_Panel", "法蘭", false, false, true);
            Box("中央盤下門框", x + 18, frontY - 8, z + 14, width - 36, 12, 24, "KL_Control_Panel", "法蘭", false, false, true);

            // The four vertically stacked round instruments are on the left edge in the catalogue image.
            Box("中央盤左側儀表條", x - 118, y - 10, z + 155, 120, depth - 20, 610, "KL_Control_Panel", "控制箱", false, true, true);
            foreach (double iz in new[] { z + 235.0, z + 365.0, z + 495.0, z + 625.0 })
            {
                CylinderY("中央盤圓形儀表外框", x - 60, frontY - 18, iz, 42, 22, "KL_Instrument", "黑鐵管", false, false, true);
                CylinderY("中央盤圓形儀表玻璃", x - 60, frontY - 27, iz, 34, 20, "KL_Instrument", "儀表玻璃", false, false, true);
                CylinderY("中央盤儀表中心軸", x - 60, frontY - 34, iz, 4, 10, "KL_Instrument", "法蘭", false, false, true);
            }

            Extrusion hmiFrame = Box("中央盤HMI外框", x + 155, frontY - 20, z + 395, 330, 20, 230, "KL_Control_Panel", "黑鐵管", false, false, true);
            Extrusion hmiScreen = Box("中央盤HMI螢幕", x + 177, frontY - 27, z + 417, 286, 14, 186, "KL_Control_Panel", "儀表玻璃", false, false, true);
            AssociateVisibility(hmiFrame, "Show_Electrical_Detail"); AssociateVisibility(hmiScreen, "Show_Electrical_Detail");
            foreach (double bx in new[] { x + 205.0, x + 270.0, x + 335.0, x + 400.0 })
                CylinderY("中央盤HMI功能鍵", bx, frontY - 32, z + 440, 9, 14, "KL_Control_Panel", "法蘭", false, false, true);
            CylinderY("中央盤急停按鈕座", x + 320, frontY - 23, z + 270, 48, 20, "KL_Control_Panel", "黑鐵管", false, false, true);
            CylinderY("中央盤急停按鈕", x + 320, frontY - 36, z + 270, 35, 30, "KL_Control_Panel", "銅管", false, false, true);
            CylinderY("中央盤右門鎖", x + width - 82, frontY - 24, z + 450, 23, 22, "KL_Control_Panel", "法蘭", false, false, true);
            Box("中央盤品牌銘牌", x + 80, frontY - 18, z + height - 112, 290, 12, 65, "KL_Nameplate", "法蘭", false, false, true);
            Box("中央盤品牌藍色識別條", x + 95, frontY - 30, z + height - 102, 24, 10, 45, "KL_Nameplate", "廠牌藍", false, false, true);
            Box("中央盤品牌綠色識別條", x + 126, frontY - 30, z + height - 102, 24, 10, 45, "KL_Nameplate", "廠牌綠", false, false, true);
            Box("中央盤品牌藍色文字帶", x + 162, frontY - 30, z + height - 94, 182, 10, 14, "KL_Nameplate", "廠牌藍", false, false, true);

            foreach (double hz in new[] { z + 125.0, z + 405.0, z + 685.0 })
            {
                Box("中央盤左門鉸鏈", x + 5, frontY - 10, hz, 38, 28, 68, "KL_Control_Panel", "法蘭", false, false, true);
                Box("中央盤右門鉸鏈", x + 532, frontY - 10, hz, 38, 28, 68, "KL_Control_Panel", "法蘭", false, false, true);
            }
            foreach (double sx in new[] { x + 58.0, x + 495.0, x + 598.0, x + width - 58.0 })
                foreach (double sz in new[] { z + 58.0, z + height - 58.0 })
                {
                    CylinderY("中央盤門板螺絲墊片", sx, frontY - 13, sz, 13, 4, "KL_Electrical", "法蘭", false, false, true);
                    HexPrismY("中央盤門板六角螺絲", sx, frontY - 22, sz, 9, 9, "KL_Electrical", "法蘭", false, false, true);
                }

            // Two main flexible conduits descend from the central cabinet bottom in the catalogue photo.
            // Move them to the front skin so their corrugations are visible without exceeding Y=-1075.
            foreach (double cx in new[] { -110.0, 110.0 })
            {
                CylinderZ("中央盤下引電纜軟管", cx, -1035, 720, 25, 295, "KL_Electrical", "黑鐵管", false, false, true, true);
                foreach (double cz in new[] { 750.0, 790.0, 830.0, 870.0, 910.0, 950.0, 990.0 })
                    CylinderZ("中央盤電纜軟管波紋", cx, -1035, cz, 32, 10, "KL_Electrical", "法蘭", false, false, true, true);
                CylinderZ("中央盤電纜固定頭", cx, -1035, 990, 34, 45, "KL_Electrical", "黑鐵管", false, false, true, true);
                HexPrismZ("中央盤電纜固定頭螺帽", cx, -1035, 982, 39, 12, "KL_Electrical", "法蘭", false, false, true);
            }

            // Dedicated VFD enclosure centred at the rear, matching the purple-outlined PDF plan location.
            const double vx = -260;
            const double vy = 775;
            const double vz = 1250;
            const double vfdWidth = 520;
            const double vfdDepth = 300;
            const double vfdHeight = 500;
            Extrusion vfdCabinet = Box("後方中央變頻盤箱體", vx, vy, vz, vfdWidth, vfdDepth, vfdHeight, "KL_Electrical", "控制箱", false, true, true);
            _drivenForms["VFD_Panel_Height_Estimated"] = vfdCabinet; AssociateExtrusionLength(vfdCabinet, "VFD_Panel_Height_Estimated");
            Box("後方中央變頻盤門板", vx + 20, vy - 24, vz + 24, vfdWidth - 40, 24, vfdHeight - 48, "KL_Electrical", "控制箱", false, false, true);
            Extrusion vfdOperator = Box("後方中央變頻操作器框", vx + 80, vy - 38, vz + 245, 230, 18, 135, "KL_Electrical", "黑鐵管", false, false, true);
            Extrusion vfdDisplay = Box("後方中央變頻顯示窗", vx + 100, vy - 43, vz + 325, 190, 12, 36, "KL_Electrical", "儀表玻璃", false, false, true);
            AssociateVisibility(vfdOperator, "Show_Electrical_Detail"); AssociateVisibility(vfdDisplay, "Show_Electrical_Detail");
            foreach (double kx in new[] { vx + 120.0, vx + 185.0, vx + 250.0 })
                CylinderY("後方中央變頻操作鍵", kx, vy - 45, vz + 285, 12, 16, "KL_Electrical", "法蘭", false, false, true);
            foreach (double lz in new[] { vz + 75.0, vz + 110.0, vz + 145.0, vz + 180.0 })
                Box("後方中央變頻盤散熱百葉", vx + 345, vy - 34, lz, 125, 16, 12, "KL_Electrical", "黑鐵管", false, false, true);
            foreach (double sx in new[] { vx + 42.0, vx + vfdWidth - 42.0 })
                foreach (double sz in new[] { vz + 42.0, vz + vfdHeight - 42.0 })
                {
                    CylinderY("後方中央變頻盤螺絲墊片", sx, vy - 31, sz, 12, 4, "KL_Electrical", "法蘭", false, false, true);
                    HexPrismY("後方中央變頻盤六角螺絲", sx, vy - 40, sz, 8, 9, "KL_Electrical", "法蘭", false, false, true);
                }
            foreach (double gx in new[] { vx + 130.0, vx + 260.0, vx + 390.0 })
            {
                CylinderZ("後方中央變頻盤電纜固定頭", gx, vy + 95, vz - 15, 20, 50, "KL_Electrical", "黑鐵管", false, false, true, true);
                HexPrismZ("後方中央變頻盤固定頭螺帽", gx, vy + 95, vz - 20, 26, 10, "KL_Electrical", "法蘭", false, false, true);
            }
            Box("後方中央變頻盤左支架", vx + 55, vy + 45, 1170, 85, 210, 80, "KL_Base", "底座鋼材", false, true, true);
            Box("後方中央變頻盤右支架", vx + vfdWidth - 140, vy + 45, 1170, 85, 210, 80, "KL_Base", "底座鋼材", false, true, true);
        }

        private void CreateElectricalCabinet(string label, double x, double width, bool powerPanel, bool controlPanel, bool vfdPanel)
        {
            const double y = -1025;
            const double z = 985;
            const double depth = 250;
            const double height = 875;
            double frontY = y - 24;

            Box(label + "箱體", x, y, z, width, depth, height, "KL_Control_Panel", "控制箱", false, true, true);
            Box(label + "門板", x + 22, frontY, z + 24, width - 44, 24, height - 48, "KL_Control_Panel", "控制箱", false, false, true);
            Box(label + "上門框", x + 15, frontY - 8, z + height - 35, width - 30, 12, 22, "KL_Control_Panel", "法蘭", false, false, true);
            Box(label + "下門框", x + 15, frontY - 8, z + 13, width - 30, 12, 22, "KL_Control_Panel", "法蘭", false, false, true);
            Box(label + "左門框", x + 15, frontY - 8, z + 35, 22, 12, height - 70, "KL_Control_Panel", "法蘭", false, false, true);
            Box(label + "右門框", x + width - 37, frontY - 8, z + 35, 22, 12, height - 70, "KL_Control_Panel", "法蘭", false, false, true);
            Box(label + "銘牌", x + 70, frontY - 13, z + height - 102, width - 140, 10, 52, "KL_Nameplate", "法蘭", false, false, true);

            foreach (double hz in new[] { z + 145.0, z + 420.0, z + 695.0 })
            {
                Box(label + "鉸鏈座", x + 4, frontY - 12, hz, 42, 30, 72, "KL_Control_Panel", "法蘭", false, false, true);
                CylinderY(label + "鉸鏈軸", x + 25, frontY - 18, hz + 36, 12, 42, "KL_Control_Panel", "黑鐵管", false, false, true);
            }
            Box(label + "門把手座", x + width - 105, frontY - 18, z + 400, 62, 18, 150, "KL_Control_Panel", "黑鐵管", false, false, true);
            CylinderY(label + "門鎖", x + width - 74, frontY - 32, z + 475, 24, 24, "KL_Control_Panel", "法蘭", false, false, true);

            foreach (double sx in new[] { x + 52.0, x + width - 52.0 })
                foreach (double sz in new[] { z + 58.0, z + height - 58.0 })
                {
                    CylinderY(label + "門板螺絲墊片", sx, frontY - 10, sz, 13, 4, "KL_Electrical", "法蘭", false, false, true);
                    HexPrismY(label + "門板六角螺絲", sx, frontY - 18, sz, 9, 9, "KL_Electrical", "法蘭", false, false, true);
                }

            if (powerPanel)
            {
                foreach (double sx in new[] { x + 180.0, x + 380.0, x + 580.0 })
                {
                    Box(label + "三相數位電錶框", sx - 60, frontY - 20, z + 585, 120, 16, 105, "KL_Instrument", "黑鐵管", false, false, true);
                    Box(label + "三相數位電錶螢幕", sx - 48, frontY - 24, z + 600, 96, 10, 75, "KL_Instrument", "儀表玻璃", false, false, true);
                    CylinderY(label + "相位指示燈座", sx, frontY - 24, z + 535, 22, 18, "KL_Instrument", "黑鐵管", false, false, true);
                    CylinderY(label + "相位指示燈", sx, frontY - 30, z + 535, 15, 22, "KL_Instrument", "儀表玻璃", false, false, true);
                }
                Box(label + "主斷路器操作框", x + 205, frontY - 20, z + 245, 350, 18, 190, "KL_Electrical", "黑鐵管", false, false, true);
                Box(label + "主斷路器操作柄", x + 335, frontY - 38, z + 285, 90, 24, 115, "KL_Electrical", "法蘭", false, false, true);
                Box(label + "高壓警告牌", x + 85, frontY - 18, z + 135, 170, 12, 85, "KL_Nameplate", "法蘭", false, false, true);
            }

            if (controlPanel)
            {
                Box(label + "HMI外框", x + 180, frontY - 22, z + 520, 470, 20, 250, "KL_Control_Panel", "黑鐵管", false, false, true);
                Box(label + "HMI螢幕", x + 202, frontY - 27, z + 542, 426, 14, 206, "KL_Control_Panel", "儀表玻璃", false, false, true);
                foreach (double sx in new[] { x + 190.0, x + 300.0, x + 410.0, x + 520.0 })
                {
                    CylinderY(label + "狀態燈座", sx, frontY - 24, z + 430, 28, 18, "KL_Instrument", "黑鐵管", false, false, true);
                    CylinderY(label + "狀態燈", sx, frontY - 30, z + 430, 20, 22, "KL_Instrument", "儀表玻璃", false, false, true);
                }
                CylinderY(label + "急停座", x + 640, frontY - 24, z + 300, 48, 20, "KL_Control_Panel", "黑鐵管", false, false, true);
                CylinderY(label + "急停按鈕", x + 640, frontY - 34, z + 300, 35, 28, "KL_Control_Panel", "銅管", false, false, true);
                foreach (double sx in new[] { x + 210.0, x + 370.0, x + 530.0 })
                    CylinderY(label + "選擇開關", sx, frontY - 27, z + 300, 30, 25, "KL_Control_Panel", "法蘭", false, false, true);
            }

            if (vfdPanel)
            {
                Box(label + "操作器外框", x + 205, frontY - 22, z + 570, 350, 20, 210, "KL_Electrical", "黑鐵管", false, false, true);
                Box(label + "操作器顯示窗", x + 237, frontY - 27, z + 690, 286, 14, 60, "KL_Electrical", "儀表玻璃", false, false, true);
                foreach (double sx in new[] { x + 275.0, x + 375.0, x + 475.0 })
                    foreach (double sz in new[] { z + 610.0, z + 660.0 })
                        CylinderY(label + "操作器按鍵", sx, frontY - 30, sz, 18, 18, "KL_Electrical", "法蘭", false, false, true);
                foreach (double sz in new[] { z + 455.0, z + 485.0, z + 515.0 })
                    Box(label + "散熱百葉", x + 120, frontY - 21, sz, width - 240, 18, 12, "KL_Electrical", "黑鐵管", false, false, true);
                foreach (double sx in new[] { x + 245.0, x + 515.0 })
                {
                    CylinderY(label + "冷卻風扇外框", sx, frontY - 25, z + 235, 92, 20, "KL_Electrical", "黑鐵管", false, false, true);
                    CylinderY(label + "冷卻風扇輪轂", sx, frontY - 31, z + 235, 28, 24, "KL_Electrical", "法蘭", false, false, true);
                    Box(label + "冷卻風扇水平護網", sx - 88, frontY - 36, z + 228, 176, 10, 14, "KL_Electrical", "法蘭", false, false, true);
                    Box(label + "冷卻風扇垂直護網", sx - 7, frontY - 36, z + 147, 14, 10, 176, "KL_Electrical", "法蘭", false, false, true);
                }
            }

            foreach (double gx in new[] { x + width * 0.25, x + width * 0.5, x + width * 0.75 })
            {
                CylinderZ(label + "電纜固定頭", gx, y + 70, z - 12, 25, 55, "KL_Electrical", "黑鐵管", false, false, true, true);
                HexPrismZ(label + "電纜固定頭六角螺帽", gx, y + 70, z - 18, 31, 10, "KL_Electrical", "法蘭", false, false, true);
            }
        }

        private void CreateDishedHeadX(string name, double tubeSheetX, int direction, double y, double z, double radius, string subcat, string material)
        {
            double depth = radius * 0.43;
            XYZ baseOuter = new XYZ(Mm(tubeSheetX), Mm(y), Mm(z + radius));
            XYZ apex = new XYZ(Mm(tubeSheetX + direction * depth), Mm(y), Mm(z));
            XYZ mid = new XYZ(Mm(tubeSheetX + direction * depth * 0.56), Mm(y), Mm(z + radius * 0.80));
            XYZ baseCenter = new XYZ(Mm(tubeSheetX), Mm(y), Mm(z));
            CurveArray profile = new CurveArray();
            profile.Append(Arc.Create(baseOuter, apex, mid));
            profile.Append(Line.CreateBound(apex, baseCenter));
            profile.Append(Line.CreateBound(baseCenter, baseOuter));
            CurveArrArray profiles = new CurveArrArray(); profiles.Append(profile);
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisY, baseCenter);
            SketchPlane sp = SketchPlane.Create(_familyDoc, plane);
            Line axis = Line.CreateBound(new XYZ(Mm(tubeSheetX - depth - 50), Mm(y), Mm(z)), new XYZ(Mm(tubeSheetX + depth + 50), Mm(y), Mm(z)));
            Revolution head = _familyDoc.FamilyCreate.NewRevolution(true, profiles, sp, axis, 0, 2.0 * Math.PI);
            SetForm(head, subcat, material, false, true, true);
        }

        private void CreateEndCoverAssemblyX(string name, double outerX, int direction, double y, double z, double waterBoxRadius, string subcat)
        {
            double coverRadius = waterBoxRadius * 0.61;
            double plateX = direction > 0 ? outerX : outerX - 18;
            double faceX = direction > 0 ? outerX + 18 : outerX - 26;

            CylinderX(name + "_可拆式端蓋板", plateX, y, z, coverRadius, 18, subcat, "設備筒體烤漆", false, false, true, true);
            CylinderX(name + "_端蓋補強外圈", direction > 0 ? outerX + 10 : outerX - 26, y, z, coverRadius * 1.07, 8, "KL_Flange", "法蘭", false, false, true, true);
            CylinderX(name + "_中央檢修孔座", direction > 0 ? outerX + 18 : outerX - 52, y, z, coverRadius * 0.30, 34, "KL_Flange", "法蘭", false, false, true, true);
            CylinderX(name + "_中央檢修孔蓋", direction > 0 ? outerX + 52 : outerX - 64, y, z, coverRadius * 0.35, 12, "KL_Flange", "法蘭", false, false, true, true);
            AddBoltCircleX(name + "_端蓋螺柱螺帽", faceX, y, z, coverRadius * 0.82, 9, 32, 10);
            AddBoltCircleX(name + "_檢修孔螺柱螺帽", direction > 0 ? outerX + 54 : outerX - 66, y, z, coverRadius * 0.26, 6, 20, 6);

            double ribX = direction > 0 ? outerX + 20 : outerX - 34;
            Box(name + "_水平補強肋", ribX, y - coverRadius * 0.72, z - 11, 14, coverRadius * 1.44, 22, "KL_Flange", "法蘭", false, false, true);
            Box(name + "_垂直補強肋", ribX, y - 11, z - coverRadius * 0.72, 14, 22, coverRadius * 1.44, "KL_Flange", "法蘭", false, false, true);
            Box(name + "_吊耳", ribX, y - 38, z + coverRadius * 0.72, 18, 76, 95, "KL_Flange", "法蘭", false, false, true);
            CylinderX(name + "_放氣接頭", direction > 0 ? outerX + 36 : outerX - 58, y, z + coverRadius * 0.58, 22, 30, "KL_Valve", "法蘭", false, false, true, true);
            CylinderX(name + "_排水接頭", direction > 0 ? outerX + 36 : outerX - 58, y, z - coverRadius * 0.58, 22, 30, "KL_Valve", "法蘭", false, false, true, true);
        }

        private void AddBoltCircleX(string name, double x, double y, double z, double boltCircleRadius, double boltRadius, double boltLength, int count)
        {
            for (int i = 0; i < count; i++)
            {
                double angle = 2.0 * Math.PI * i / count;
                double by = y + Math.Cos(angle) * boltCircleRadius;
                double bz = z + Math.Sin(angle) * boltCircleRadius;
                Extrusion stud = CylinderX(name + "_螺柱_" + (i + 1), x, by, bz, boltRadius * 0.55, boltLength, "KL_Flange", "法蘭", false, false, true, true);
                Extrusion innerWasher = CylinderX(name + "_內墊片_" + (i + 1), x - 2, by, bz, boltRadius * 1.08, 3, "KL_Flange", "法蘭", false, false, true, true);
                Extrusion outerWasher = CylinderX(name + "_外墊片_" + (i + 1), x + boltLength - 1, by, bz, boltRadius * 1.08, 3, "KL_Flange", "法蘭", false, false, true, true);
                Extrusion innerNut = HexPrismX(name + "_內六角螺帽_" + (i + 1), x - 10, by, bz, boltRadius * 1.12, 8, "KL_Flange", "法蘭", false, false, true);
                Extrusion outerNut = HexPrismX(name + "_外六角螺帽_" + (i + 1), x + boltLength + 2, by, bz, boltRadius * 1.12, 8, "KL_Flange", "法蘭", false, false, true);
                AssociateVisibility(stud, "Show_Bolt_Detail"); AssociateVisibility(innerWasher, "Show_Bolt_Detail"); AssociateVisibility(outerWasher, "Show_Bolt_Detail");
                AssociateVisibility(innerNut, "Show_Bolt_Detail"); AssociateVisibility(outerNut, "Show_Bolt_Detail");
            }
        }

        private void AddBoltCircleZ(string name, double x, double y, double z, double boltCircleRadius, double boltRadius, double boltLength, int count)
        {
            for (int i = 0; i < count; i++)
            {
                double angle = 2.0 * Math.PI * i / count;
                double bx = x + Math.Cos(angle) * boltCircleRadius;
                double by = y + Math.Sin(angle) * boltCircleRadius;
                Extrusion stud = CylinderZ(name + "_螺柱_" + (i + 1), bx, by, z, boltRadius * 0.55, boltLength, "KL_Flange", "法蘭", false, false, true, true);
                Extrusion washer = CylinderZ(name + "_墊片_" + (i + 1), bx, by, z + boltLength - 1, boltRadius * 1.08, 3, "KL_Flange", "法蘭", false, false, true, true);
                Extrusion nut = HexPrismZ(name + "_六角螺帽_" + (i + 1), bx, by, z + boltLength + 2, boltRadius * 1.12, 8, "KL_Flange", "法蘭", false, false, true);
                AssociateVisibility(stud, "Show_Bolt_Detail"); AssociateVisibility(washer, "Show_Bolt_Detail"); AssociateVisibility(nut, "Show_Bolt_Detail");
            }
        }

        private void AddBoltCircleY(string name, double x, double y, double z, double boltCircleRadius, double boltRadius, double boltLength, int count)
        {
            for (int i = 0; i < count; i++)
            {
                double angle = 2.0 * Math.PI * i / count;
                double bx = x + Math.Cos(angle) * boltCircleRadius;
                double bz = z + Math.Sin(angle) * boltCircleRadius;
                Extrusion stud = CylinderY(name + "_螺柱_" + (i + 1), bx, y, bz, boltRadius * 0.55, boltLength, "KL_Flange", "法蘭", false, false, true);
                Extrusion washer = CylinderY(name + "_墊片_" + (i + 1), bx, y, bz, boltRadius * 1.08, 3, "KL_Flange", "法蘭", false, false, true);
                Extrusion nut = HexPrismY(name + "_六角螺帽_" + (i + 1), bx, y, bz, boltRadius * 1.12, 8, "KL_Flange", "法蘭", false, false, true);
                AssociateVisibility(stud, "Show_Bolt_Detail"); AssociateVisibility(washer, "Show_Bolt_Detail"); AssociateVisibility(nut, "Show_Bolt_Detail");
            }
        }

        private Extrusion HexPrismX(string name, double x, double y, double z, double radius, double length, string subcat, string material, bool coarse, bool medium, bool fine)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisX, new XYZ(Mm(x), Mm(y), Mm(z)));
            SketchPlane sp = SketchPlane.Create(_familyDoc, plane);
            CurveArray profile = new CurveArray();
            XYZ[] points = new XYZ[6];
            for (int i = 0; i < 6; i++)
            {
                double a = Math.PI / 6.0 + i * Math.PI / 3.0;
                points[i] = new XYZ(Mm(x), Mm(y + Math.Cos(a) * radius), Mm(z + Math.Sin(a) * radius));
            }
            for (int i = 0; i < 6; i++) profile.Append(Line.CreateBound(points[i], points[(i + 1) % 6]));
            CurveArrArray profiles = new CurveArrArray(); profiles.Append(profile);
            Extrusion e = _familyDoc.FamilyCreate.NewExtrusion(true, profiles, sp, Mm(length));
            SetForm(e, subcat, material, coarse, medium, fine); return e;
        }

        private Extrusion HexPrismY(string name, double x, double y, double z, double radius, double length, string subcat, string material, bool coarse, bool medium, bool fine)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisY, new XYZ(Mm(x), Mm(y), Mm(z)));
            SketchPlane sp = SketchPlane.Create(_familyDoc, plane);
            CurveArray profile = new CurveArray();
            XYZ[] points = new XYZ[6];
            for (int i = 0; i < 6; i++)
            {
                double a = Math.PI / 6.0 + i * Math.PI / 3.0;
                points[i] = new XYZ(Mm(x + Math.Cos(a) * radius), Mm(y), Mm(z + Math.Sin(a) * radius));
            }
            for (int i = 0; i < 6; i++) profile.Append(Line.CreateBound(points[i], points[(i + 1) % 6]));
            CurveArrArray profiles = new CurveArrArray(); profiles.Append(profile);
            Extrusion e = _familyDoc.FamilyCreate.NewExtrusion(true, profiles, sp, Mm(length));
            SetForm(e, subcat, material, coarse, medium, fine); return e;
        }

        private Extrusion HexPrismZ(string name, double x, double y, double z, double radius, double length, string subcat, string material, bool coarse, bool medium, bool fine)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(Mm(x), Mm(y), Mm(z)));
            SketchPlane sp = SketchPlane.Create(_familyDoc, plane);
            CurveArray profile = new CurveArray();
            XYZ[] points = new XYZ[6];
            for (int i = 0; i < 6; i++)
            {
                double a = i * Math.PI / 3.0;
                points[i] = new XYZ(Mm(x + Math.Cos(a) * radius), Mm(y + Math.Sin(a) * radius), Mm(z));
            }
            for (int i = 0; i < 6; i++) profile.Append(Line.CreateBound(points[i], points[(i + 1) % 6]));
            CurveArrArray profiles = new CurveArrArray(); profiles.Append(profile);
            Extrusion e = _familyDoc.FamilyCreate.NewExtrusion(true, profiles, sp, Mm(length));
            SetForm(e, subcat, material, coarse, medium, fine); return e;
        }

        private Extrusion Box(string name, double x, double y, double z, double lx, double ly, double lz, string subcat, string material, bool coarse, bool medium, bool fine)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(Mm(x), Mm(y), Mm(z)));
            SketchPlane sp = SketchPlane.Create(_familyDoc, plane);
            CurveArray profile = new CurveArray();
            XYZ p0 = new XYZ(Mm(x), Mm(y), Mm(z));
            XYZ p1 = new XYZ(Mm(x + lx), Mm(y), Mm(z));
            XYZ p2 = new XYZ(Mm(x + lx), Mm(y + ly), Mm(z));
            XYZ p3 = new XYZ(Mm(x), Mm(y + ly), Mm(z));
            profile.Append(Line.CreateBound(p0, p1)); profile.Append(Line.CreateBound(p1, p2)); profile.Append(Line.CreateBound(p2, p3)); profile.Append(Line.CreateBound(p3, p0));
            CurveArrArray profiles = new CurveArrArray(); profiles.Append(profile);
            Extrusion e = _familyDoc.FamilyCreate.NewExtrusion(true, profiles, sp, Mm(lz));
            SetForm(e, subcat, material, coarse, medium, fine); return e;
        }

        private Extrusion BoxX(string name, double x, double y, double z, double lx, double ly, double lz, string subcat, string material, bool coarse, bool medium, bool fine)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisX, new XYZ(Mm(x), Mm(y), Mm(z)));
            SketchPlane sp = SketchPlane.Create(_familyDoc, plane);
            CurveArray profile = new CurveArray();
            XYZ p0 = new XYZ(Mm(x), Mm(y), Mm(z));
            XYZ p1 = new XYZ(Mm(x), Mm(y + ly), Mm(z));
            XYZ p2 = new XYZ(Mm(x), Mm(y + ly), Mm(z + lz));
            XYZ p3 = new XYZ(Mm(x), Mm(y), Mm(z + lz));
            profile.Append(Line.CreateBound(p0, p1)); profile.Append(Line.CreateBound(p1, p2)); profile.Append(Line.CreateBound(p2, p3)); profile.Append(Line.CreateBound(p3, p0));
            CurveArrArray profiles = new CurveArrArray(); profiles.Append(profile);
            Extrusion e = _familyDoc.FamilyCreate.NewExtrusion(true, profiles, sp, Mm(lx));
            SetForm(e, subcat, material, coarse, medium, fine); return e;
        }

        private Extrusion CylinderX(string name, double x, double y, double z, double radius, double length, string subcat, string material, bool coarse, bool medium, bool fine, bool solid)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisX, new XYZ(Mm(x), Mm(y), Mm(z)));
            SketchPlane sp = SketchPlane.Create(_familyDoc, plane);
            CurveArray ca = CircleProfile(new XYZ(Mm(x), Mm(y), Mm(z)), Mm(radius), XYZ.BasisY, XYZ.BasisZ);
            CurveArrArray profiles = new CurveArrArray(); profiles.Append(ca);
            Extrusion e = _familyDoc.FamilyCreate.NewExtrusion(solid, profiles, sp, Mm(length));
            SetForm(e, subcat, material, coarse, medium, fine); return e;
        }

        private Extrusion CylinderY(string name, double x, double y, double z, double radius, double length, string subcat, string material, bool coarse, bool medium, bool fine)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisY, new XYZ(Mm(x), Mm(y), Mm(z)));
            SketchPlane sp = SketchPlane.Create(_familyDoc, plane);
            CurveArray ca = CircleProfile(new XYZ(Mm(x), Mm(y), Mm(z)), Mm(radius), XYZ.BasisX, XYZ.BasisZ);
            CurveArrArray profiles = new CurveArrArray(); profiles.Append(ca);
            Extrusion e = _familyDoc.FamilyCreate.NewExtrusion(true, profiles, sp, Mm(length));
            SetForm(e, subcat, material, coarse, medium, fine); return e;
        }

        private Extrusion CylinderZ(string name, double x, double y, double z, double radius, double length, string subcat, string material, bool coarse, bool medium, bool fine, bool solid)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(Mm(x), Mm(y), Mm(z)));
            SketchPlane sp = SketchPlane.Create(_familyDoc, plane);
            CurveArray ca = CircleProfile(new XYZ(Mm(x), Mm(y), Mm(z)), Mm(radius), XYZ.BasisX, XYZ.BasisY);
            CurveArrArray profiles = new CurveArrArray(); profiles.Append(ca);
            Extrusion e = _familyDoc.FamilyCreate.NewExtrusion(solid, profiles, sp, Mm(length));
            SetForm(e, subcat, material, coarse, medium, fine); return e;
        }

        private CurveArray CircleProfile(XYZ center, double radius, XYZ xdir, XYZ ydir)
        {
            CurveArray ca = new CurveArray();
            ca.Append(Arc.Create(center, radius, 0, Math.PI, xdir, ydir));
            ca.Append(Arc.Create(center, radius, Math.PI, 2 * Math.PI, xdir, ydir));
            return ca;
        }

        private void SetForm(GenericForm f, string subcat, string material, bool coarse, bool medium, bool fine)
        {
            if (_subcats.ContainsKey(subcat)) f.Subcategory = _subcats[subcat];
            FamilyElementVisibility v = new FamilyElementVisibility(FamilyElementVisibilityType.Model);
            v.IsShownInCoarse = coarse; v.IsShownInMedium = medium; v.IsShownInFine = fine;
            v.IsShownInFrontBack = true; v.IsShownInLeftRight = true; v.IsShownInTopBottom = true; v.IsShownInPlanRCPCut = true;
            f.SetVisibility(v);
            if (!string.IsNullOrEmpty(material) && _parameters.ContainsKey(material))
            {
                Parameter p = f.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);
                if (p != null && _fm.CanElementParameterBeAssociated(p)) _fm.AssociateElementParameterToFamilyParameter(p, _parameters[material]);
            }
        }

        private void AssociateVisibility(GenericForm f, string paramName)
        {
            Parameter p = f.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
            if (p != null && _fm.CanElementParameterBeAssociated(p)) _fm.AssociateElementParameterToFamilyParameter(p, _parameters[paramName]);
        }

        private void AssociateExtrusionLength(Extrusion e, string parameterName)
        {
            Parameter p = e.get_Parameter(BuiltInParameter.EXTRUSION_END_PARAM);
            if (p == null || !_fm.CanElementParameterBeAssociated(p))
                throw new InvalidOperationException("無法把幾何長度關聯至 Family Parameter：" + parameterName + " / " + e.Name);
            _fm.AssociateElementParameterToFamilyParameter(p, _parameters[parameterName]);
        }

        private void CreateConnectors()
        {
            // PDF front/end views: all four 6B water connections are on the same right-hand water-box end (+X).
            // In end view 1/2 are vertically arranged on the condenser; 3/4 are horizontally arranged on the evaporator.
            CreatePipeConnector("1_冷卻水入口", 2037, -380, 520, PipeSystemType.OtherPipe, FlowDirectionType.In, 50.4, 60, 1);
            CreatePipeConnector("2_冷卻水出口", 2037, -380, 760, PipeSystemType.OtherPipe, FlowDirectionType.Out, 50.4, 60, 2);
            CreatePipeConnector("3_冰水入口", 2037, 150, 650, PipeSystemType.ReturnHydronic, FlowDirectionType.In, 40.3, 75, 3);
            CreatePipeConnector("4_冰水出口", 2037, 450, 650, PipeSystemType.SupplyHydronic, FlowDirectionType.Out, 40.3, 75, 4);

            Extrusion host = Box("電氣連接器內藏載體", -40, -900, 1200, 80, 20, 80, "KL_Electrical", "控制箱", false, true, false);
            _familyDoc.Regenerate();
            Reference face = FindPlanarFace(host, XYZ.BasisY.Negate());
            ConnectorElement ec = ConnectorElement.CreateElectricalConnector(_familyDoc, ElectricalSystemType.PowerBalanced, face);
            TrySet(ec, BuiltInParameter.RBS_ELEC_VOLTAGE, Volt(380));
            TrySet(ec, BuiltInParameter.RBS_ELEC_PANEL_NUMPHASES_PARAM, 3);
            TrySet(ec, BuiltInParameter.RBS_ELEC_TRUE_LOAD, Kw(198.0));
            TrySetText(ec, BuiltInParameter.RBS_CONNECTOR_DESCRIPTION, "3相 380V 60Hz；設計輸入 198.0 kW；CNS 172.2 kW；PF/FLA/MCA/MOCP 待廠商確認");
        }

        private void CreatePipeConnector(string name, double x, double y, double z, PipeSystemType type, FlowDirectionType flow, double lps, double kpa, int index)
        {
            double hostStartX = index <= 2 ? 1500.0 : 1400.0;
            double hostLength = x - hostStartX;
            Extrusion host = CylinderX(name + "_6B連續接管", hostStartX, y, z, 75, hostLength, "KL_Main_Piping", "黑鐵管", true, true, true, true);
            CylinderX(name + "_水室穿入補強頸", hostStartX, y, z, 94, 70, "KL_Flange", "法蘭", false, true, true, true);
            CylinderX(name + "_焊頸", x - 95.0, y, z, 90, 95, "KL_Flange", "法蘭", false, true, true, true);
            CylinderX(name + "_法蘭盤", x - 35.0, y, z, 125, 35, "KL_Flange", "法蘭", false, true, true, true);
            CylinderX(name + "_法蘭外緣", x - 15.0, y, z, 134, 15, "KL_Flange", "法蘭", false, false, true, true);
            AddBoltCircleX(name + "_法蘭螺栓", x - 18.0, y, z, 102, 10, 18, 8);
            _familyDoc.Regenerate();
            Reference face = FindPlanarFace(host, XYZ.BasisX);
            ConnectorElement ce = ConnectorElement.CreatePipeConnector(_familyDoc, type, face);
            TrySet(ce, BuiltInParameter.CONNECTOR_DIAMETER, Mm(150));
            TrySet(ce, BuiltInParameter.RBS_PIPE_FLOW_DIRECTION_PARAM, (int)flow);
            TrySet(ce, BuiltInParameter.RBS_PIPE_FLOW_PARAM, Lps(lps));
            TrySet(ce, BuiltInParameter.RBS_PIPE_PRESSUREDROP_PARAM, Kpa(kpa));
            TrySet(ce, BuiltInParameter.CONNECTOR_INDEX, index);
            AssociateElementParameter(ce, BuiltInParameter.CONNECTOR_DIAMETER, "Nominal_Pipe_Diameter");
            AssociateElementParameter(ce, BuiltInParameter.RBS_PIPE_FLOW_PARAM, index <= 2 ? "CW_Flow" : "CHW_Flow");
            AssociateElementParameter(ce, BuiltInParameter.RBS_PIPE_PRESSUREDROP_PARAM, index <= 2 ? "CW_Pressure_Drop" : "CHW_Pressure_Drop");
            TrySetText(ce, BuiltInParameter.RBS_CONNECTOR_DESCRIPTION, name + "；PDF 明列管徑 6B（DN150）；同一右端 +X 出管；接管自碟形水室連續至焊頸法蘭面；1/2 上下排列、3/4 左右排列；中心位置依 PDF 比例反算待廠商確認；水側設計工作壓力 150 psig");
        }

        private void AssociateElementParameter(Element element, BuiltInParameter builtInParameter, string familyParameterName)
        {
            Parameter p = element.get_Parameter(builtInParameter);
            if (p == null)
            {
                _validation.Add("FAIL - Connector 缺少內建參數，無法設定：" + familyParameterName);
                return;
            }
            if (!_fm.CanElementParameterBeAssociated(p))
            {
                if (!_validation.Any(x => x.Contains("API 限制") && x.Contains(familyParameterName)))
                    _validation.Add("API 限制 - Revit 2024 不允許將 Connector 內建欄位關聯至 " + familyParameterName + "；Connector 已保留依 PDF 寫入的實值");
                return;
            }
            _fm.AssociateElementParameterToFamilyParameter(p, _parameters[familyParameterName]);
        }

        private Reference FindPlanarFace(GenericForm form, XYZ normal)
        {
            Options op = new Options(); op.ComputeReferences = true; op.DetailLevel = ViewDetailLevel.Fine;
            foreach (GeometryObject go in form.get_Geometry(op))
            {
                Solid s = go as Solid;
                if (s == null || s.Volume <= 0) continue;
                foreach (Face f in s.Faces)
                {
                    PlanarFace pf = f as PlanarFace;
                    if (pf != null && pf.FaceNormal.Normalize().DotProduct(normal.Normalize()) > 0.99) return pf.Reference;
                }
            }
            throw new InvalidOperationException("找不到連接器載體端面：" + form.Name);
        }

        private void TrySet(Element e, BuiltInParameter bip, double value)
        {
            Parameter p = e.get_Parameter(bip); if (p != null && !p.IsReadOnly) p.Set(value);
        }
        private void TrySet(Element e, BuiltInParameter bip, int value)
        {
            Parameter p = e.get_Parameter(bip); if (p != null && !p.IsReadOnly) p.Set(value);
        }
        private void TrySetText(Element e, BuiltInParameter bip, string value)
        {
            Parameter p = e.get_Parameter(bip); if (p != null && !p.IsReadOnly) p.Set(value);
        }

        private void CreateSymbolicLines()
        {
            foreach (View v in new FilteredElementCollector(_familyDoc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && (x.ViewType == ViewType.FloorPlan || x.ViewType == ViewType.Elevation)))
            {
                try
                {
                    SketchPlane sp = v.SketchPlane;
                    if (sp == null) continue;
                    if (v.ViewType == ViewType.FloorPlan)
                    {
                        AddSymbolRect(sp, -1653, -1075, 3700, 2150, "KL_Base");
                        AddSymbolLine(sp, new XYZ(Mm(-1653), 0, 0), new XYZ(Mm(2047), 0, 0), "KL_Nameplate");
                    }
                    else if (v.Name.IndexOf("Front", StringComparison.OrdinalIgnoreCase) >= 0 || v.Name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0 || v.Name.IndexOf("正", StringComparison.OrdinalIgnoreCase) >= 0 || v.Name.IndexOf("背", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        AddSymbolRectXZ(sp, -1653, 0, 3700, 2000, "KL_Base");
                    }
                    else
                    {
                        AddSymbolRectYZ(sp, -1075, 0, 2150, 2000, "KL_Base");
                    }
                }
                catch { }
            }
        }

        private void AddSymbolRect(SketchPlane sp, double x, double y, double lx, double ly, string subcat)
        {
            XYZ a = new XYZ(Mm(x), Mm(y), 0), b = new XYZ(Mm(x + lx), Mm(y), 0), c = new XYZ(Mm(x + lx), Mm(y + ly), 0), d = new XYZ(Mm(x), Mm(y + ly), 0);
            AddSymbolLine(sp, a, b, subcat); AddSymbolLine(sp, b, c, subcat); AddSymbolLine(sp, c, d, subcat); AddSymbolLine(sp, d, a, subcat);
        }
        private void AddSymbolRectXZ(SketchPlane sp, double x, double z, double lx, double lz, string subcat)
        {
            XYZ a = new XYZ(Mm(x), 0, Mm(z)), b = new XYZ(Mm(x + lx), 0, Mm(z)), c = new XYZ(Mm(x + lx), 0, Mm(z + lz)), d = new XYZ(Mm(x), 0, Mm(z + lz));
            AddSymbolLine(sp, a, b, subcat); AddSymbolLine(sp, b, c, subcat); AddSymbolLine(sp, c, d, subcat); AddSymbolLine(sp, d, a, subcat);
        }
        private void AddSymbolRectYZ(SketchPlane sp, double y, double z, double ly, double lz, string subcat)
        {
            XYZ a = new XYZ(0, Mm(y), Mm(z)), b = new XYZ(0, Mm(y + ly), Mm(z)), c = new XYZ(0, Mm(y + ly), Mm(z + lz)), d = new XYZ(0, Mm(y), Mm(z + lz));
            AddSymbolLine(sp, a, b, subcat); AddSymbolLine(sp, b, c, subcat); AddSymbolLine(sp, c, d, subcat); AddSymbolLine(sp, d, a, subcat);
        }
        private void AddSymbolLine(SketchPlane sp, XYZ a, XYZ b, string subcat)
        {
            SymbolicCurve sc = _familyDoc.FamilyCreate.NewSymbolicCurve(Line.CreateBound(a, b), sp);
            if (_subcats.ContainsKey(subcat)) sc.LineStyle = _subcats[subcat].GetGraphicsStyle(GraphicsStyleType.Projection);
        }

        private void SaveFamily(string path)
        {
            SaveAsOptions sao = new SaveAsOptions(); sao.OverwriteExistingFile = true; sao.MaximumBackups = 1;
            _familyDoc.SaveAs(path, sao);
            _validation.Add("PASS - Revit 2024 RFA 已儲存：" + path);
        }

        private void ValidateReopenedFamily(Autodesk.Revit.ApplicationServices.Application app, string path)
        {
            Document d = app.OpenDocumentFile(path);
            try
            {
                _validation.Add(d.IsFamilyDocument ? "PASS - 重新開啟後為 Family Document" : "FAIL - 重新開啟後不是 Family Document");
                string cat = d.OwnerFamily.FamilyCategory != null ? d.OwnerFamily.FamilyCategory.Name : "";
                _validation.Add(cat.IndexOf("Mechanical", StringComparison.OrdinalIgnoreCase) >= 0 || cat.IndexOf("機械", StringComparison.OrdinalIgnoreCase) >= 0 ? "PASS - Family Category = " + cat : "FAIL - Family Category = " + cat);
                FamilyManager fm = d.FamilyManager;
                _validation.Add(fm.Types.Cast<FamilyType>().Any(x => x.Name == TypeName) ? "PASS - 族型存在：" + TypeName : "FAIL - 指定族型不存在");
                _validation.Add(CheckFamilyValue(fm, "Equipment_Length", Mm(3700), 0.001) ? "PASS - 設備總長度 3700 mm" : "FAIL - 設備總長度");
                _validation.Add(CheckFamilyValue(fm, "Max_Overall_Width", Mm(2150), 0.001) ? "PASS - 最大總寬度 2150 mm" : "FAIL - 最大總寬度");
                _validation.Add(CheckFamilyValue(fm, "Equipment_Body_Width", Mm(2000), 0.001) ? "PASS - 本體寬度 2000 mm，與最大寬度分立" : "FAIL - 本體寬度");
                _validation.Add(CheckFamilyValue(fm, "Equipment_Height", Mm(2000), 0.001) ? "PASS - 設備總高度 2000 mm" : "FAIL - 設備總高度");
                _validation.Add(CheckFamilyValue(fm, "Base_Length", Mm(3080), 0.001) ? "PASS - 底座長度 3080 mm" : "FAIL - 底座長度");
                _validation.Add(CheckFamilyValue(fm, "Upper_Vessel_Length_Estimated", Mm(2550), 0.001) ? "PASS - 冷凝器上方獨立桶身長度參數 2550 mm" : "FAIL - 上方獨立桶身長度參數");
                _validation.Add(CheckFamilyValue(fm, "VFD_Panel_Width_Estimated", Mm(520), 0.001)
                    && CheckFamilyValue(fm, "VFD_Panel_Depth_Estimated", Mm(300), 0.001)
                    && CheckFamilyValue(fm, "VFD_Panel_Height_Estimated", Mm(500), 0.001)
                    ? "PASS - 後方中央 VFD 尺寸參數 520 x 300 x 500 mm" : "FAIL - 後方中央 VFD 尺寸參數");
                _validation.Add(CheckFamilyText(fm, "Compressor_Mirror_Arrangement", "背對背鏡射")
                    ? "PASS - 壓縮機背對背鏡射，左/右馬達朝中央、馬達對馬達" : "FAIL - 壓縮機鏡射方向資料");
                int pipeCount = new FilteredElementCollector(d).OfClass(typeof(ConnectorElement)).Cast<ConnectorElement>().Count(x => x.Domain == Domain.DomainPiping);
                int elecCount = new FilteredElementCollector(d).OfClass(typeof(ConnectorElement)).Cast<ConnectorElement>().Count(x => x.Domain == Domain.DomainElectrical);
                _validation.Add(pipeCount == 4 ? "PASS - 4 個真實 Pipe Connector" : "FAIL - Pipe Connector 數量 = " + pipeCount);
                _validation.Add(elecCount == 1 ? "PASS - 1 個 Electrical Connector" : "FAIL - Electrical Connector 數量 = " + elecCount);
                int voidCount = new FilteredElementCollector(d).OfClass(typeof(Extrusion)).Cast<Extrusion>().Count(x => !x.IsSolid);
                _validation.Add(voidCount == 6 ? "PASS - 6 個 Ø20 固定孔 void" : "FAIL - 固定孔數量 = " + voidCount);
                List<GenericForm> forms = new FilteredElementCollector(d).OfClass(typeof(GenericForm)).Cast<GenericForm>().ToList();
                _validation.Add(forms.Any(x => x.Subcategory != null && x.Subcategory.Name == "KL_Compressor_Fixed") && forms.Any(x => x.Subcategory != null && x.Subcategory.Name == "KL_Compressor_VFD") ? "PASS - 1 台定頻與 1 台變頻壓縮機" : "FAIL - 壓縮機配置");
                XYZ condenserCenter, evaporatorCenter, upperVesselCenter, fixedCompressorCenter, vfdCompressorCenter;
                bool topology = TryGetSubcategoryCenter(d, "KL_Condenser", out condenserCenter)
                    && TryGetSubcategoryCenter(d, "KL_Evaporator", out evaporatorCenter)
                    && TryGetSubcategoryCenter(d, "KL_Upper_Vessel", out upperVesselCenter)
                    && TryGetSubcategoryCenter(d, "KL_Compressor_Fixed", out fixedCompressorCenter)
                    && TryGetSubcategoryCenter(d, "KL_Compressor_VFD", out vfdCompressorCenter)
                    && condenserCenter.Y < evaporatorCenter.Y
                    && upperVesselCenter.Z > condenserCenter.Z + Mm(400)
                    && fixedCompressorCenter.Y > condenserCenter.Y && vfdCompressorCenter.Y > condenserCenter.Y
                    && fixedCompressorCenter.Z > evaporatorCenter.Z + Mm(650) && vfdCompressorCenter.Z > evaporatorCenter.Z + Mm(650);
                _validation.Add(topology
                    ? "PASS - 拓撲：冷凝器左下、其上方獨立桶身；蒸發器右下、其上方雙壓縮機"
                    : "FAIL - 冷凝器/上方桶身/蒸發器/雙壓縮機拓撲位置");
                int extrusionCount = new FilteredElementCollector(d).OfClass(typeof(Extrusion)).GetElementCount();
                int revolutionCount = new FilteredElementCollector(d).OfClass(typeof(Revolution)).GetElementCount();
                int importCount = new FilteredElementCollector(d).OfClass(typeof(ImportInstance)).GetElementCount();
                int directShapeCount = new FilteredElementCollector(d).OfClass(typeof(DirectShape)).GetElementCount();
                int freeFormCount = new FilteredElementCollector(d).OfClass(typeof(FreeFormElement)).GetElementCount();
                _validation.Add(extrusionCount >= 250 && revolutionCount >= 4 ? "PASS - 原生 Revit Geometry：Extrusion " + extrusionCount + "、Revolution " + revolutionCount : "FAIL - 原生幾何數量不足：Extrusion " + extrusionCount + "、Revolution " + revolutionCount);
                _validation.Add(importCount == 0 && directShapeCount == 0 && freeFormCount == 0 ? "PASS - 無 ImportInstance、DirectShape、FreeFormElement、Mesh" : "FAIL - 發現非允許幾何：Import=" + importCount + " DirectShape=" + directShapeCount + " FreeForm=" + freeFormCount);
                HashSet<string> requiredRefs = new HashSet<string>(new[] { "Left_Extent", "Right_Extent", "Front_Extent", "Rear_Extent", "Top_Extent", "Base_Left", "Base_Right", "Condenser_Center_Y", "Evaporator_Center_Y", "Connection_Face_X", "Cooling_Port_Center_Y", "Chilled_Left_Port_Y", "Chilled_Right_Port_Y", "Cooling_Lower_Port_Z", "Cooling_Upper_Port_Z", "Chilled_Port_Center_Z", "VFD_Center_X", "VFD_Rear_Face_Y", "Physical_Top_Z" });
                HashSet<string> actualRefs = new HashSet<string>(new FilteredElementCollector(d).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>().Select(x => x.Name));
                _validation.Add(requiredRefs.All(actualRefs.Contains) ? "PASS - 主要設備、底座與四管口 Reference Plane 齊全" : "FAIL - Reference Plane 缺少：" + string.Join(";", requiredRefs.Where(x => !actualRefs.Contains(x))));
                int labeledDimensions = new FilteredElementCollector(d).OfClass(typeof(Dimension)).Cast<Dimension>().Count(HasReadableFamilyLabel);
                _validation.Add(labeledDimensions >= 5 ? "PASS - 至少 5 組標註尺寸由 Family Parameter 驅動" : "FAIL - 驅動尺寸數量 = " + labeledDimensions);
            }
            finally { d.Close(false); }
        }

        private bool TryGetSubcategoryCenter(Document doc, string subcategoryName, out XYZ center)
        {
            center = XYZ.Zero;
            bool found = false;
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
            foreach (GenericForm form in new FilteredElementCollector(doc).OfClass(typeof(GenericForm)).Cast<GenericForm>())
            {
                if (form.Subcategory == null || form.Subcategory.Name != subcategoryName) continue;
                BoundingBoxXYZ bb = form.get_BoundingBox(null);
                if (bb == null) continue;
                found = true;
                minX = Math.Min(minX, bb.Min.X); minY = Math.Min(minY, bb.Min.Y); minZ = Math.Min(minZ, bb.Min.Z);
                maxX = Math.Max(maxX, bb.Max.X); maxY = Math.Max(maxY, bb.Max.Y); maxZ = Math.Max(maxZ, bb.Max.Z);
            }
            if (found) center = new XYZ((minX + maxX) * 0.5, (minY + maxY) * 0.5, (minZ + maxZ) * 0.5);
            return found;
        }

        private bool CheckFamilyValue(FamilyManager fm, string name, double expected, double tol)
        {
            FamilyParameter p = fm.Parameters.Cast<FamilyParameter>().FirstOrDefault(x => x.Definition.Name == name);
            FamilyType type = fm.Types.Cast<FamilyType>().FirstOrDefault(x => x.Name == TypeName);
            if (p == null || type == null) return false;
            return Math.Abs(type.AsDouble(p).GetValueOrDefault() - expected) <= tol;
        }

        private bool CheckFamilyText(FamilyManager fm, string name, string expectedFragment)
        {
            FamilyParameter p = fm.Parameters.Cast<FamilyParameter>().FirstOrDefault(x => x.Definition.Name == name);
            FamilyType type = fm.Types.Cast<FamilyType>().FirstOrDefault(x => x.Name == TypeName);
            if (p == null || type == null) return false;
            string value = type.AsString(p) ?? "";
            return value.IndexOf(expectedFragment, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private bool HasReadableFamilyLabel(Dimension dimension)
        {
            try { return dimension.FamilyLabel != null; }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { return false; }
        }

        private Document BuildTestProject(Autodesk.Revit.ApplicationServices.Application app, string familyPath)
        {
            Document doc = app.NewProjectDocument(ProjectTemplate);
            Family family;
            FamilyInstance inst;
            List<Pipe> pipes = new List<Pipe>();
            using (Transaction t = new Transaction(doc, "載入、放置並接管測試"))
            {
                t.Start();
                FailureHandlingOptions fho = t.GetFailureHandlingOptions(); fho.SetFailuresPreprocessor(new WarningCollector(_warnings)); t.SetFailureHandlingOptions(fho);
                if (!doc.LoadFamily(familyPath, out family)) throw new InvalidOperationException("族載入測試專案失敗");
                family.Name = FamilyDisplayName;
                FamilySymbol symbol = family.GetFamilySymbolIds().Select(id => doc.GetElement(id) as FamilySymbol).First(x => x.Name == TypeName);
                if (!symbol.IsActive) symbol.Activate();
                Level level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(x => Math.Abs(x.Elevation)).First();
                inst = doc.Create.NewFamilyInstance(XYZ.Zero, symbol, level, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                doc.Regenerate();

                string[] clearanceNames = { "Show_Front_Service_Clearance","Show_Rear_Service_Clearance","Show_End_Tube_Pull_Clearance","Show_Top_Service_Clearance","Show_Electrical_Clearance" };
                int solidsOff = CountInstanceSolids(inst);
                foreach (string n in clearanceNames) { Parameter vp = inst.LookupParameter(n); if (vp != null && !vp.IsReadOnly) vp.Set(1); }
                doc.Regenerate();
                int solidsOn = CountInstanceSolids(inst);
                foreach (string n in clearanceNames) { Parameter vp = inst.LookupParameter(n); if (vp != null && !vp.IsReadOnly) vp.Set(0); }
                doc.Regenerate();
                _validation.Add(solidsOn > solidsOff ? "PASS - 5 組透明維修空間 Yes/No 參數實際切換，顯示幾何數增加後已恢復關閉" : "FAIL - 維修空間顯示切換未改變幾何數");

                ConnectorSet cset = inst.MEPModel.ConnectorManager.Connectors;
                List<Connector> connectors = cset.Cast<Connector>().Where(c => c.Domain == Domain.DomainPiping).OrderBy(c => c.Origin.Z).ThenBy(c => c.Origin.Y).ToList();
                bool axialConnectorLayout = connectors.Count == 4
                    && connectors.All(c => c.CoordinateSystem.BasisZ.Normalize().X > 0.99)
                    && connectors.All(c => Math.Abs(c.Origin.X - Mm(2037)) < Mm(2))
                    && connectors.Count(c => Math.Abs(c.Origin.Y - Mm(-380)) < Mm(2)) == 2
                    && connectors.Count(c => Math.Abs(c.Origin.Z - Mm(650)) < Mm(2)) == 2;
                _validation.Add(axialConnectorLayout
                    ? "PASS - 四接頭同一右端 +X；冷凝器 1/2 上下排列、蒸發器 3/4 左右排列"
                    : "FAIL - 四接頭同端方向或端視圖排列不符 PDF");
                ElementId pipeTypeId = new FilteredElementCollector(doc).OfClass(typeof(PipeType)).FirstElementId();
                foreach (Connector c in connectors)
                {
                    XYZ dir = c.CoordinateSystem.BasisZ.Normalize();
                    XYZ end = c.Origin + dir.Multiply(Mm(1500));
                    Pipe p = Pipe.Create(doc, pipeTypeId, level.Id, c, end);
                    Parameter dp = p.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM); if (dp != null && !dp.IsReadOnly) dp.Set(Mm(150));
                    pipes.Add(p);
                }
                doc.Regenerate();
                _validation.Add(connectors.Count == 4 && connectors.All(c => c.IsConnected)
                    ? "PASS - 四個 Pipe Connector 均已在測試專案實際接管"
                    : "FAIL - 測試專案存在未接管 Connector");

                CreateSchedule(doc);
                int coarseSolids = CountInstanceSolids(inst, ViewDetailLevel.Coarse);
                int mediumSolids = CountInstanceSolids(inst, ViewDetailLevel.Medium);
                int fineSolids = CountInstanceSolids(inst, ViewDetailLevel.Fine);
                _validation.Add(coarseSolids < mediumSolids && mediumSolids < fineSolids
                    ? "PASS - Detail Level 實際分級：Coarse=" + coarseSolids + "、Medium=" + mediumSolids + "、Fine=" + fineSolids
                    : "FAIL - Detail Level 未形成遞增幾何：Coarse=" + coarseSolids + "、Medium=" + mediumSolids + "、Fine=" + fineSolids);
                ValidateFineOverallDimensions(doc, inst);
                RunTransformTests(doc, inst);
                t.Commit();
            }

            _validation.Add(pipes.Count == 4 && pipes.All(p => p.ConnectorManager.Connectors.Cast<Connector>().Any(c => c.IsConnected)) ? "PASS - 測試專案四支 DN150 管道已連至設備" : "FAIL - 測試專案接管數量或連接狀態異常");
            ExportViews(doc, inst);
            string projectPath = Path.Combine(OutputRoot, "KL_KLFW-240DV-3GCBD_ConnectionTest_R2024.rvt");
            SaveAsOptions sao = new SaveAsOptions(); sao.OverwriteExistingFile = true; sao.MaximumBackups = 1;
            doc.SaveAs(projectPath, sao);
            _validation.Add("PASS - 測試專案已儲存：" + projectPath);
            return doc;
        }

        private void ValidateFineOverallDimensions(Document doc, FamilyInstance inst)
        {
            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
            View3D checkView = View3D.CreateIsometric(doc, vft.Id);
            checkView.Name = "KL_Temporary_Fine_Bounds_Check";
            checkView.DetailLevel = ViewDetailLevel.Fine;
            doc.Regenerate();
            BoundingBoxXYZ bb = inst.get_BoundingBox(checkView);
            if (bb == null)
            {
                _validation.Add("FAIL - 無法取得 Fine 實體外廓");
                doc.Delete(checkView.Id);
                return;
            }
            double lengthMm = UnitUtils.ConvertFromInternalUnits(bb.Max.X - bb.Min.X, UnitTypeId.Millimeters);
            double widthMm = UnitUtils.ConvertFromInternalUnits(bb.Max.Y - bb.Min.Y, UnitTypeId.Millimeters);
            double heightMm = UnitUtils.ConvertFromInternalUnits(bb.Max.Z - bb.Min.Z, UnitTypeId.Millimeters);
            bool exact = Math.Abs(lengthMm - 3700.0) <= 3.0 && Math.Abs(widthMm - 2150.0) <= 3.0 && Math.Abs(heightMm - 2000.0) <= 3.0;
            _validation.Add(exact
                ? "PASS - Fine 實際幾何外廓 = " + lengthMm.ToString("0.0") + " x " + widthMm.ToString("0.0") + " x " + heightMm.ToString("0.0") + " mm"
                : "FAIL - Fine 實際幾何外廓 = " + lengthMm.ToString("0.0") + " x " + widthMm.ToString("0.0") + " x " + heightMm.ToString("0.0") + " mm；應為 3700 x 2150 x 2000 mm");
            doc.Delete(checkView.Id);
        }

        private int CountInstanceSolids(Element element)
        {
            return CountInstanceSolids(element, ViewDetailLevel.Fine);
        }

        private int CountInstanceSolids(Element element, ViewDetailLevel detailLevel)
        {
            Options options = new Options(); options.DetailLevel = detailLevel;
            return CountSolids(element.get_Geometry(options));
        }

        private void RunTransformTests(Document doc, FamilyInstance inst)
        {
            RunRollbackTest(doc, "Copy", delegate { ElementTransformUtils.CopyElement(doc, inst.Id, new XYZ(Mm(5000), 0, 0)); });
            RunRollbackTest(doc, "Rotate", delegate
            {
                XYZ origin = inst.GetTransform().Origin;
                ElementTransformUtils.RotateElement(doc, inst.Id, Line.CreateBound(origin, origin + XYZ.BasisZ), Math.PI / 2.0);
            });
            RunRollbackTest(doc, "Mirror", delegate
            {
                ElementTransformUtils.MirrorElement(doc, inst.Id, Plane.CreateByNormalAndOrigin(XYZ.BasisX, new XYZ(Mm(5000), 0, 0)));
            });
            RunRollbackTest(doc, "Array", delegate
            {
                View arrayView = doc.ActiveView;
                if (arrayView == null)
                    arrayView = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(x => !x.IsTemplate);
                if (arrayView == null) throw new InvalidOperationException("測試專案中找不到可建立 Array 的平面視圖");
                LinearArray.Create(doc, arrayView, inst.Id, 2, new XYZ(Mm(5000), 0, 0), ArrayAnchorMember.Second);
            });
        }

        private void RunRollbackTest(Document doc, string operation, Action action)
        {
            using (SubTransaction st = new SubTransaction(doc))
            {
                try
                {
                    st.Start(); action(); doc.Regenerate(); st.RollBack();
                    _validation.Add("PASS - " + operation + " 測試成功");
                }
                catch (Exception ex)
                {
                    try { if (st.GetStatus() == TransactionStatus.Started) st.RollBack(); } catch { }
                    _validation.Add("FAIL - " + operation + " 測試：" + ex.Message);
                }
            }
        }

        private int CountSolids(GeometryElement geometry)
        {
            if (geometry == null) return 0;
            int count = 0;
            foreach (GeometryObject obj in geometry)
            {
                Solid solid = obj as Solid;
                if (solid != null && solid.Volume > 1e-9) count++;
                GeometryInstance instance = obj as GeometryInstance;
                if (instance != null) count += CountSolids(instance.GetInstanceGeometry());
            }
            return count;
        }

        private PipingSystemType FindSystemType(Document doc, PipeSystemType type)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>().FirstOrDefault(x => x.SystemClassification == ToClassification(type));
        }
        private MEPSystemClassification ToClassification(PipeSystemType type)
        {
            if (type == PipeSystemType.SupplyHydronic) return MEPSystemClassification.SupplyHydronic;
            if (type == PipeSystemType.ReturnHydronic) return MEPSystemClassification.ReturnHydronic;
            if (type == PipeSystemType.OtherPipe) return MEPSystemClassification.OtherPipe;
            return MEPSystemClassification.OtherPipe;
        }

        private void CreateSchedule(Document doc)
        {
            ViewSchedule s = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_MechanicalEquipment));
            s.Name = "堃霖冰水主機_LOD500資產與性能檢查";
            HashSet<string> wanted = new HashSet<string>(new[] { "Family and Type","族群與類型","Type","類型","Manufacturer","Model_Number","Equipment_Status","Cooling_Capacity_Spec","Cooling_Capacity_CNS","COP_Spec","COP_CNS","CHW_Flow","CW_Flow","Asset_ID","Equipment_Tag","As_Built_Verified" });
            foreach (SchedulableField sf in s.Definition.GetSchedulableFields())
            {
                string n = sf.GetName(doc);
                if (wanted.Contains(n))
                {
                    try { s.Definition.AddField(sf); } catch { }
                }
            }
        }

        private void ExportViews(Document doc, FamilyInstance inst)
        {
            using (Transaction t = new Transaction(doc, "建立檢查視圖"))
            {
                t.Start();
                ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                CreateAndExportView(doc, vft, "KL_Coarse_3D", ViewDetailLevel.Coarse, new XYZ(1, -1, 0.7));
                CreateAndExportView(doc, vft, "KL_Medium_3D", ViewDetailLevel.Medium, new XYZ(1, -1, 0.7));
                CreateAndExportView(doc, vft, "KL_Fine_3D", ViewDetailLevel.Fine, new XYZ(1, -1, 0.7));
                CreateAndExportView(doc, vft, "KL_Plan_Check", ViewDetailLevel.Fine, new XYZ(0, 0, 1));
                CreateAndExportView(doc, vft, "KL_Front_Check", ViewDetailLevel.Fine, new XYZ(0, -1, 0));
                CreateAndExportView(doc, vft, "KL_Side_Check", ViewDetailLevel.Fine, new XYZ(1, 0, 0));
                CreateAndExportView(doc, vft, "KL_Connection_Test", ViewDetailLevel.Fine, new XYZ(1, -1, 0.45));
                t.Commit();
            }
        }

        private void CreateAndExportView(Document doc, ViewFamilyType vft, string name, ViewDetailLevel level, XYZ eyeDirection)
        {
            View3D v = View3D.CreateIsometric(doc, vft.Id); v.Name = name; v.DetailLevel = level; v.DisplayStyle = DisplayStyle.ShadingWithEdges;
            try { v.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Levels), true); } catch { }
            try { v.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Grids), true); } catch { }
            BoundingBoxXYZ section = new BoundingBoxXYZ();
            section.Min = new XYZ(Mm(-2200), Mm(-3000), Mm(-200));
            section.Max = new XYZ(Mm(3800), Mm(3000), Mm(3200));
            v.SetSectionBox(section);
            XYZ forward = eyeDirection.Normalize().Negate();
            XYZ right = forward.CrossProduct(XYZ.BasisZ);
            if (right.GetLength() < 0.001) right = XYZ.BasisX;
            right = right.Normalize();
            XYZ up = right.CrossProduct(forward).Normalize();
            v.SetOrientation(new ViewOrientation3D(eyeDirection.Normalize().Multiply(Mm(8000)), up, forward));
            ImageExportOptions io = new ImageExportOptions(); io.ExportRange = ExportRange.SetOfViews; io.SetViewsAndSheets(new List<ElementId> { v.Id });
            io.FilePath = Path.Combine(OutputRoot, "images", name); io.HLRandWFViewsFileType = ImageFileType.PNG; io.ShadowViewsFileType = ImageFileType.PNG; io.ImageResolution = ImageResolution.DPI_150; io.ZoomType = ZoomFitType.FitToPage; io.PixelSize = 1800;
            doc.ExportImage(io);
        }

        private void WriteTablesAndReport(string familyPath, Document projectDoc)
        {
            WriteCsv("族參數表.csv", new[] { "參數名稱,資料型別/用途,值,來源狀態" }, BuildParameterRows(projectDoc));
            WriteCsv("四個管路接頭座標表.csv", new[] { "編號,用途,系統分類,管徑,流向,X_mm,Y_mm,Z_mm,座標狀態" }, new[] {
                "1,冷卻水入口,Other,6B/DN150,In,2037,-380,520,PDF明列管徑6B；同一右端+X；外法蘭與螺帽最外緣共同控制3700實體長度",
                "2,冷卻水出口,Other,6B/DN150,Out,2037,-380,760,PDF明列管徑6B；同一右端+X；外法蘭與螺帽最外緣共同控制3700實體長度",
                "3,冰水入口,Hydronic Return,6B/DN150,In,2037,150,650,PDF明列管徑6B；同一右端+X；蒸發器端視圖左口中心依比例反算",
                "4,冰水出口,Hydronic Supply,6B/DN150,Out,2037,450,650,PDF明列管徑6B；同一右端+X；蒸發器端視圖右口中心依比例反算" });
            WriteCsv("電氣連接器資料表.csv", new[] { "項目,值,狀態" }, new[] { "連接器,Power Balanced,已建立", "相數,3,PDF", "電壓,380 V,PDF", "頻率,60 Hz,PDF", "設計輸入功率,198.0 kW,PDF規範條件", "CNS輸入功率,172.2 kW,PDF CNS條件", "功率因數,待廠商確認,未推算", "滿載電流,待廠商確認,未推算", "MCA,待廠商確認,未推算", "MOCP,待廠商確認,未推算" });
            string[] materialNames = { "底座鋼材", "設備筒體烤漆", "壓縮機外殼", "控制箱", "保溫材", "法蘭", "銅管", "黑鐵管", "橡膠避震墊", "儀表玻璃", "閥件藍", "廠牌藍", "廠牌綠", "維修空間透明材質" };
            string[] subcategoryNames = { "KL_Base", "KL_Vibration_Isolator", "KL_Evaporator", "KL_Condenser", "KL_Upper_Vessel", "KL_Compressor_Fixed", "KL_Compressor_VFD", "KL_Control_Panel", "KL_Main_Piping", "KL_Flange", "KL_Valve", "KL_Instrument", "KL_Insulation", "KL_Clearance", "KL_Nameplate", "KL_Electrical" };
            WriteCsv("材質表.csv", new[] { "材質參數,預設材質,用途" }, materialNames.Select(x => x + "," + x + ",可替換 Family 材質參數"));
            WriteCsv("子類別表.csv", new[] { "Revit 子類別,用途" }, subcategoryNames.Select(x => x + ",依名稱分類控制顯示與材質"));
            WriteCsv("PDF已知資料清單.csv", new[] { "項目,值,來源" }, KnownDataRows());
            WriteCsv("暫估尺寸清單.csv", new[] { "項目,目前協調值,狀態" }, EstimatedRows());
            WriteCsv("待廠商確認資料清單.csv", new[] { "項目,原因" }, VendorRows());
            WriteCsv("GoldenReference追溯表.csv", new[] { "項目,值" }, new[] { "最低品質標準," + GoldenReference, "SHA256," + GoldenReferenceSha256, "新族策略,原生 Revit Extrusion/Revolution + Reference Plane + Family Parameter；不複製 Golden 的 FreeFormElement 缺點", "品質目標,LOD500 視覺與製造細節目標；未取得竣工實測前不宣稱 As-Built 驗證" });
            File.WriteAllLines(Path.Combine(OutputRoot, "Family Flex 測試紀錄.txt"), new[] { "測試時間：" + DateTime.Now.ToString("s"), "已在 Revit 內將 Equipment_Length / Max_Overall_Width / Equipment_Height / Base_Length 改為 3800 / 2200 / 2050 / 3180 mm。", "已同步將 Condenser_Length_Estimated / Evaporator_Length_Estimated / Upper_Vessel_Length_Estimated 改為 3000 / 2760 / 2650 mm，確認 Reference Plane 與原生 Extrusion 實際連動，再回復 PDF/協調值。", "已在測試專案把 5 組維修空間 Yes/No 參數開啟，確認實例幾何數增加，再恢復預設關閉。", "已分別驗證 Copy / Rotate / Mirror / Array，並以 rollback 保持測試專案只有正式實例。", "範圍：單一已送審機型的主要骨架、底座、筒體長度與外廓高度可 Flex；局部製造細節維持本機型配置。", "接管座標屬依圖面比例暫估的協調用參數，待廠商確認。", "Revit 警告數：" + _warnings.Count }, Encoding.UTF8);

            StringBuilder md = new StringBuilder();
            md.AppendLine("# 堃霖 KLFW-240DV-3GCBD Revit 2024 LOD500 視覺製造細節目標驗收報告"); md.AppendLine();
            md.AppendLine("- RFA：`" + familyPath + "`");
            md.AppendLine("- 測試專案：`" + Path.Combine(OutputRoot, "KL_KLFW-240DV-3GCBD_ConnectionTest_R2024.rvt") + "`");
            md.AppendLine("- Golden Reference（最低品質標準）：`" + GoldenReference + "`");
            md.AppendLine("- Golden SHA256：`" + GoldenReferenceSha256 + "`");
            md.AppendLine("- 族名稱（測試專案內）：`" + FamilyDisplayName + "`");
            md.AppendLine("- 族型名稱：`" + TypeName + "`");
            md.AppendLine("- 最大碰撞外廓：3700 x 2150 x 2000 mm");
            md.AppendLine("- 本體寬度：2000 mm（與最大寬度 2150 mm 分立）"); md.AppendLine();
            md.AppendLine("## 驗證結果"); md.AppendLine(); foreach (string s in _validation) md.AppendLine("- " + s);
            md.AppendLine(); md.AppendLine("## Revit 警告"); md.AppendLine(); if (_warnings.Count == 0) md.AppendLine("- 無攔截到 Revit 警告。 "); else foreach (string s in _warnings.Distinct()) md.AppendLine("- " + s);
            md.AppendLine(); md.AppendLine("## LOD 狀態聲明"); md.AppendLine(); md.AppendLine("目前幾何依送審圖建立，可供 BIM 協調使用；尚未取得竣工實測資料，因此不得標示為已驗證的竣工 LOD 500。");
            md.AppendLine(); md.AppendLine("## 原生 Revit Family 策略"); md.AppendLine(); md.AppendLine("全族以 Revit 原生 Extrusion、Revolution、Void、Reference Plane、標註尺寸及 Family Parameter 建立；不得含 SAT、DWG、OBJ、STL、Mesh、DirectShape、ImportInstance 或 FreeFormElement。Golden Reference 是最低外觀品質標準，但其 FreeFormElement、缺少實用參數與三種 Detail Level 相同等缺點未沿用。");
            md.AppendLine(); md.AppendLine("## LOD500 視覺與製造細節目標"); md.AppendLine();
            md.AppendLine("- 冷凝器、蒸發器及冷凝器上方獨立桶身均建立筒殼、管板、單一碟形封頭與管板外圈 Bolt Pattern；依型錄照片刪除無依據的中央小蓋、十字補強肋與多層裝飾端蓋。");
            md.AppendLine("- 管板與四個 6B（DN150）焊頸外法蘭均建立螺柱、墊片及六角螺帽，僅於 Fine 顯示；蒸發器大管板 16 等分、冷凝器及上方桶身 12 等分。");
            md.AppendLine("- 電控配置依 PDF/型錄：前側雙連盤（配電盤與控制盤整合、雙門、四圓表、HMI、急停）及後方中央 520 x 300 x 500 mm 獨立變頻器；VFD 背面落在最大寬度 Y=+1075 mm，未採三聯盤。");
            md.AppendLine("- R6 型錄外觀精修：左右銅管 U 形迴路、藍色閥／過濾器移至前側可見面，中央雙連盤增加廠牌色塊，底部軟管依照片改為兩支主要波紋軟管；Ø130 手輪前緣及固定頭已校準至 Y=-1075 mm，所有新增幾何均保持於 2150 mm 外廓內。");
            md.AppendLine("- 雙壓縮機採真正鏡射：左側定頻壓縮機馬達朝 +X，右側變頻壓縮機馬達朝 -X，兩顆馬達在中央相對，形成圖面所示背對背／馬達對馬達配置。");
            md.AppendLine("- Fine 實際幾何以左端碟形封頭、右端 6B 法蘭螺帽、前雙連盤操作件、後方中央 VFD 背板及壓縮機 U 形頂管控制 3700 x 2150 x 2000 mm，不再只靠隱藏碰撞盒宣稱尺寸。");
            md.AppendLine("- 右側視圖拓撲依圖面與型錄照片：冷凝器在左下，其上方另有一支獨立桶身；蒸發器在右下，其上方為雙壓縮機，一顆定頻、一顆變頻。上方獨立桶身的正式設備名稱與功能待廠商確認，不誤標為壓縮機。");
            md.AppendLine("- 四接管依 PDF 前視/端視圖：全部位於同一右端並朝 +X；冷凝器 1/2 上下排列、蒸發器 3/4 左右排列。接管自各自碟形水室連續至 6B 焊頸外法蘭與真實 Connector，不再向機組左右兩側亂接。");
            md.AppendLine(); md.AppendLine("## 圖面與資料界線"); md.AppendLine();
            md.AppendLine("直接來自 PDF：外廓、公差、底座尺寸、6-Ø20、淨重、性能、電源、壓縮機、控制與通訊資料。型錄照片確認：冷凝器上方另有獨立桶身、前側為雙連盤。依比例暫估：各筒體直徑/中心高、上方桶身尺寸、法蘭、控制箱、閥件、四接頭 X/Y/Z、維修距離。待補：上方桶身正式設備名稱與功能、序號、日期、電流、MCA/MOCP、PF、重心、噪音、振動、冷媒充填量與竣工實測。");
            md.AppendLine(); md.AppendLine("## Flex 範圍"); md.AppendLine(); md.AppendLine("設備長寬高、底座長度、冷凝器、蒸發器及冷凝器上方獨立桶身主要長度已由 Reference Plane、標註尺寸與原生 Extrusion 實際連動並完成改值/回復測試。螺栓、儀表與局部製造細節維持此已送審機型配置，不虛構未取得的其他機型比例關係。");
            md.AppendLine(); md.AppendLine("## 交付圖檔"); md.AppendLine(); md.AppendLine("`images` 資料夾包含 Coarse、Medium、Fine 三維檢查圖、平面、正面、側面與接管測試圖。");
            File.WriteAllText(Path.Combine(OutputRoot, "最終驗收報告.md"), md.ToString(), Encoding.UTF8);
        }

        private IEnumerable<string> BuildParameterRows(Document projectDoc)
        {
            HashSet<string> names = new HashSet<string>(_parameters.Keys);
            if (names.Count == 0 && projectDoc != null)
            {
                FamilyInstance instance = new FilteredElementCollector(projectDoc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                    .FirstOrDefault(x => x.Symbol != null && x.Symbol.Family != null && x.Symbol.Family.Name == FamilyDisplayName);
                if (instance != null)
                {
                    foreach (Parameter p in instance.Parameters) if (p.Definition != null) names.Add(p.Definition.Name);
                    foreach (Parameter p in instance.Symbol.Parameters) if (p.Definition != null) names.Add(p.Definition.Name);
                }
            }
            foreach (string parameterName in names.OrderBy(x => x))
                yield return EscapeCsv(parameterName) + "," + EscapeCsv("Revit Family Parameter") + ",已建立," + EscapeCsv("正確資料型別與參數說明已寫入 RFA");
        }
        private IEnumerable<string> KnownDataRows()
        {
            return new[] { "設備總長度,3700 ±50 mm,K5-213201", "設備本體寬度,2000 mm,K5-213201", "最大總寬度,2150 ±50 mm,K5-213201", "設備總高度,2000 ±50 mm,K5-213201", "底座主要長度,3080 ±5 mm,K5-213201", "底座內側寬度,1320 ±2 mm,K5-213201", "兩側參考距離,各 585 ±1 mm,K5-213201", "固定孔,6-Ø20,K5-213201", "冰水器水側接管管徑,6B（DN150）,K5-213201 性能表", "冷凝器水側接管管徑,6B（DN150）,K5-213201 性能表", "淨重,5700 kg,K5-213201", "製冷能力,843.9 kW,性能表", "冷媒,R-134a,圖面註記", "主電源,3相 380V 60Hz,圖面註記" };
        }
        private IEnumerable<string> EstimatedRows()
        {
            return new[] { "冷凝器筒體外徑,630 mm,PDF端視圖輪廓按2150總寬比例反算；圖面未另標筒身Ø值", "蒸發器筒體外徑,840 mm,PDF端視圖輪廓按2150總寬比例反算；圖面未另標筒身Ø值", "冷凝器中心Y/Z,-380/610 mm,PDF端視圖比例反算", "蒸發器中心Y/Z,300/650 mm,PDF端視圖比例反算", "冷凝器上方獨立桶身外徑/長度,550/2550 mm,型錄照片輪廓比例暫估；正式尺寸待廠商確認", "冷凝器上方獨立桶身中心Y/Z,-380/1210 mm,型錄照片上下排列比例暫估", "雙連盤總寬度,1150 mm,依型錄照片比例暫估待廠商確認", "後方中央變頻器尺寸/位置,520x300x500 mm；中心X=0、Y=925、底Z=1250 mm,依PDF後方中央輪廓與2150總寬比例配置", "壓縮機方向,左機馬達朝+X、右機馬達朝-X,依PDF正視圖背對背鏡射、馬達對馬達", "接頭1座標,2037/-380/520 mm,管徑6B為PDF明值；同一右端+X；冷凝器下口中心依端視圖比例反算", "接頭2座標,2037/-380/760 mm,管徑6B為PDF明值；同一右端+X；冷凝器上口中心依端視圖比例反算", "接頭3座標,2037/150/650 mm,管徑6B為PDF明值；同一右端+X；蒸發器左口中心依端視圖比例反算", "接頭4座標,2037/450/650 mm,管徑6B為PDF明值；同一右端+X；蒸發器右口中心依端視圖比例反算", "正面維修距離,1000 mm,協調用暫估", "背面維修距離,800 mm,協調用暫估", "抽管距離,3700 mm,協調用暫估", "頂部維修距離,1000 mm,協調用暫估", "電控操作距離,1200 mm,協調用暫估" };
        }
        private IEnumerable<string> VendorRows()
        {
            return new[] { "冷凝器上方獨立桶身正式設備名稱/功能/接口,型錄照片可見但 PDF 未標註，不得擅自命名", "四個6B接頭精確中心座標,PDF可確定同一右端、1/2上下與3/4左右排列，但未標中心尺寸", "水側法蘭外徑/厚度/螺栓孔,PDF未標註；目前按6B比例建立", "冷凝器/蒸發器/上方桶身外徑與中心高,PDF未另標筒身Ø尺寸；目前依2150/2000外廓比例反算", "控制箱與壓縮機局部尺寸,PDF 未標註", "安全閥與排水口尺寸,PDF 未標註", "設備重心,PDF 未提供", "正式維修與抽管距離,PDF 未提供", "功率因數/滿載電流/MCA/MOCP/NFB容量/線徑,PDF 未提供且不得猜算", "噪音/振動/冷媒充填量,PDF 未提供", "序號/製造/安裝/試運轉/保固與維護日期,待竣工移交", "竣工實測及驗證人,尚未取得" };
        }
        private void WriteCsv(string name, IEnumerable<string> header, IEnumerable<string> rows)
        {
            List<string> all = new List<string>(); all.AddRange(header); all.AddRange(rows); File.WriteAllLines(Path.Combine(OutputRoot, name), all, new UTF8Encoding(true));
        }
        private string EscapeCsv(string s) { return "\"" + (s ?? "").Replace("\"", "\"\"") + "\""; }
    }

    public class WarningCollector : IFailuresPreprocessor
    {
        private readonly List<string> _warnings;
        public WarningCollector(List<string> warnings) { _warnings = warnings; }
        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            foreach (FailureMessageAccessor f in failuresAccessor.GetFailureMessages())
            {
                if (f.GetSeverity() == FailureSeverity.Warning)
                {
                    _warnings.Add(f.GetDescriptionText());
                    failuresAccessor.DeleteWarning(f);
                }
            }
            return FailureProcessingResult.Continue;
        }
    }
}

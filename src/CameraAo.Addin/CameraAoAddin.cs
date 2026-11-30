// Add-in "Camera ao" cho RobotStudio 2026 - v0.4
// Kien truc 4 phan:
//   CameraAo.Model     : mo hinh camera (cau hinh, pinhole, tu the, metadata)  - khong phu thuoc RobotStudio
//   CameraAo.Transport : ghi thu muc + file .done, gui TCP co ACK              - khong phu thuoc RobotStudio
//   BoChup.cs          : CHUP (GraphicControl rieng, khoa chuot, ScreenShot W x H)
//   CameraAoAddin.cs   : GIAO DIEN + dieu phoi (ribbon, nut, log)
// Don vi: API RobotStudio dung met + radian (rieng GraphicControl.FieldOfView dung DO va la goc NGANG); mo hinh dung mm + do.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using ABB.Robotics.Math;
using ABB.Robotics.RobotStudio;
using ABB.Robotics.RobotStudio.Environment;
using ABB.Robotics.RobotStudio.Stations;
using CameraAo.Model;
using CameraAo.Transport;

namespace CameraAo.Addin
{
    public static class CameraAoAddin
    {
        static CauHinhCamera _ch;
        static MoHinhPinhole _mh;
        static List<string> _canhBao = new List<string>();
        static readonly BoChup _bo = new BoChup();
        static readonly VeVungNhin _ve = new VeVungNhin();

        static int _chiSo;              // so thu tu anh trong phien
        static string _thuMucPhien;     // thu muc anh cua phien hien tai

        // Diem vao: RobotStudio goi khi nap add-in. Khong lam viec lau o day.
        public static void AddinMain()
        {
            try
            {
                _bo.LayTuTheCamera = LayTuTheCamera;
                _bo.LayMoHinh = () => _mh;
                _bo.Log = Log;
                _bo.DaCapNhat = cam => { try { _ve.Ve(Station.ActiveStation, _bo.Control, cam, _mh, _ch.Ten); } catch { } };
                TriggerDo.ChupAnh = ChupAnh;
                TriggerDo.Log = Log;
                TriggerDo.LayCauHinh = () => _ch.Trigger;
                TriggerDo.KhoiTao();
                NapCauHinh();
                TaoRibbon();
                // Trigger DO tu noi (khong con nut): khi mo/doi station va khi controller ao chay xong
                Project.ActiveProjectChanged += (s, e) => { try { TriggerDo.TuKetNoi(Station.ActiveStation); } catch (Exception ex) { Log("LOI tu noi trigger: " + ex.Message); } };
                try { TriggerDo.TuKetNoi(Station.ActiveStation); } catch (Exception ex) { Log("LOI tu noi trigger: " + ex.Message); }
                Log("Da nap add-in Camera ao v0.8. " + MoTaCauHinh());
                TuKiemTra.HenGioNeuCan(ChayTuKiemTra, Log);
            }
            catch (Exception ex)
            {
                Logger.AddMessage(new LogMessage("[Camera ao] LOI khi nap add-in: " + ex));
            }
        }

        // =====================================================================
        // GIAO DIEN
        // =====================================================================
        static void TaoRibbon()
        {
            var tab = new RibbonTab("CameraAo.Tab", "Camera ảo");

            var nhomCam = new RibbonGroup("CameraAo.NhomCamera", "Camera");
            ThemNut(nhomCam, "CameraAo.MoCamera", "Mở camera", MoCamera);
            ThemNut(nhomCam, "CameraAo.Chup", "Chụp ảnh", () => ChupAnh("nut"));
            ThemNut(nhomCam, "CameraAo.PhienMoi", "Phiên mới", PhienMoi);

            var nhomCh = new RibbonGroup("CameraAo.NhomCauHinh", "Cấu hình");
            ThemNut(nhomCh, "CameraAo.NapLai", "Nạp lại cấu hình", () => { NapCauHinh(); Log("Da nap lai. " + MoTaCauHinh()); _ve.Xoa(); if (_bo.DaMo) MoCamera(); });
            ThemNut(nhomCh, "CameraAo.ThongTin", "Thông tin", ThongTin);   // in ca trang thai trigger DO
            // Tu kiem tra: khong con nut, van chay duoc bang bien moi truong CAMERAAO_TU_KIEM_TRA=1 (TuKiemTra.cs)
            // Trigger DO: khong con nut, plugin tu noi (TriggerDo.TuKetNoi)

            tab.Groups.Add(nhomCam);
            tab.Groups.Add(nhomCh);
            UIEnvironment.RibbonTabs.Add(tab);
        }

        static void ThemNut(RibbonGroup nhom, string id, string chu, Action khiBam)
        {
            var nut = new CommandBarButton(id, chu);
            nut.DefaultEnabled = true;
            nut.ExecuteCommand += (s, e) =>
            {
                try { khiBam(); }
                catch (Exception ex) { Log("LOI (" + chu + "): " + ex.Message + "\n" + ex); }
            };
            nhom.Controls.Add(nut);
            nhom.SetControlLayout(nut, RibbonControlLayout.Large);
        }

        static void MoCamera()
        {
            var st = Station.ActiveStation;
            if (st == null) { Log("Hay mo station truoc."); return; }
            _bo.MoCuaSo(st, TieuDe());
            TriggerDo.TuKetNoi(st);
            var cam = LayTuTheCamera();
            if (!cam.HasValue) { Log("Da mo cua so camera nhung chua lay duoc tu the (task dang chon khong co robot?)"); return; }
            Log(MoTaGocGan());
            var (tuThat, vaoThat, fovThat) = _bo.GocNhinThucTe();
            Log(string.Create(CultureInfo.InvariantCulture,
                $"Da mo cua so camera. Camera can dat tai {cam.Value.T} mm, nhin theo {cam.Value.TrucZ}. Khung nhin thuc te: mat {tuThat} mm, huong {(vaoThat - tuThat).Normalized()}, FOV ngang {fovThat:F2} do."));
        }

        static string TieuDe() => FormattableString.Invariant(
            $"Camera ảo – {_ch.Ten} | {_mh.Rong}x{_mh.Cao} | FOV {_mh.FovNgangDo:F1}° x {_mh.FovDocDo:F1}°");

        // =====================================================================
        // CAU HINH
        // =====================================================================
        static string ThuMucAddin() => Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

        /// <summary>
        /// Tim file cau hinh: duong dan ghi trong "duong_dan_cau_hinh.txt" (build.ps1 tao) canh DLL,
        /// neu khong co thi "CAM1.json" canh DLL.
        /// </summary>
        static string TimFileCauHinh()
        {
            string troi = Path.Combine(ThuMucAddin(), "duong_dan_cau_hinh.txt");
            if (File.Exists(troi))
            {
                string p = File.ReadAllText(troi).Trim();
                if (File.Exists(p)) return p;
            }
            return Path.Combine(ThuMucAddin(), "CAM1.json");
        }

        static void NapCauHinh()
        {
            string f = TimFileCauHinh();
            if (!File.Exists(f))
            {
                _ch = new CauHinhCamera();
                Log("Khong thay file cau hinh (" + f + ") -> dung gia tri mac dinh.");
            }
            else _ch = CauHinhCamera.Doc(f);

            var loi = _ch.KiemTra(out _canhBao);
            if (loi.Count > 0)
            {
                Log("Cau hinh LOI: " + string.Join("; ", loi) + " -> dung gia tri mac dinh.");
                _ch = new CauHinhCamera();
                _ch.KiemTra(out _canhBao);
            }
            foreach (var c in _canhBao) Log("CANH BAO cau hinh: " + c);
            _mh = _ch.TaoMoHinh();
            _thuMucPhien = null;    // cau hinh moi -> phien moi
        }

        static string MoTaCauHinh()
        {
            var (vr, vc) = _mh.VungNhinMm(300);
            var f = _ch.FlangeToCamera;
            return string.Create(CultureInfo.InvariantCulture,
                $"Camera '{_ch.Ten}' ({_ch.MoTa}): {_mh.Rong}x{_mh.Cao} px, fx={_mh.Fx} fy={_mh.Fy} cx={_mh.Cx} cy={_mh.Cy}, FOV {_mh.FovNgangDo:F2} x {_mh.FovDocDo:F2} do, vung nhin o 300 mm = {vr:F0} x {vc:F0} mm. Gan so voi TCP tool dang chon (khong co -> tool0): ({f.XMm}, {f.YMm}, {f.ZMm}) mm, ({f.RxDo}, {f.RyDo}, {f.RzDo}) do. File: {_ch.DuongDanFile}");
        }

        static void ThongTin()
        {
            Log(MoTaCauHinh());
            Log("Thu muc anh: " + _ch.ThuMucAnhTuyetDoi() + (_thuMucPhien != null ? " | phien hien tai: " + _thuMucPhien + ", da chup " + _chiSo + " anh" : ""));
            Log(MoTaGocGan());
            var cam = LayTuTheCamera();
            if (cam.HasValue) Log("Camera hien tai: vi tri " + cam.Value.T + " mm, huong nhin " + cam.Value.TrucZ);
            Log(TriggerDo.TrangThai());
        }

        // =====================================================================
        // DIEU PHOI: tinh tu the -> chup -> metadata -> ghi -> gui
        // =====================================================================

        /// <summary>
        /// Goc gan camera trong world (mm): TCP cua tool dang chon (Home > Tool, vd MyTool);
        /// khong co tool hoac dang chon tool0 -> mat bich (tool0). Tra ve null neu task khong co robot.
        /// </summary>
        static (TuThe goc, string ten)? LayGocGan()
        {
            var task = Station.ActiveStation?.ActiveTask;
            var robot = task?.Mechanism;
            if (robot == null) return null;
            RsToolData tool = null;
            try { tool = task.ActiveTool; } catch { }
            if (tool != null && !string.Equals(tool.Name, "tool0", StringComparison.OrdinalIgnoreCase))
                return (ChuyenDoiRs.TuMatrix4(tool.Frame.GlobalMatrix), tool.Name);
            return (ChuyenDoiRs.TuMatrix4(robot.GetFlange(0).GlobalMatrix), "tool0");
        }

        /// <summary>Tu the camera trong world (mm) = goc gan (TCP tool dang chon, hoac tool0) * flange_to_camera (tu cau hinh).</summary>
        static TuThe? LayTuTheCamera()
        {
            var g = LayGocGan();
            if (!g.HasValue) return null;
            return g.Value.goc.Nhan(_ch.TuTheFlangeToCamera());
        }

        /// <summary>Mo ta goc gan dang dung; voi tool khac tool0 in them TCP so voi mat bich de doi chieu voi tooldata.</summary>
        static string MoTaGocGan()
        {
            var g = LayGocGan();
            if (!g.HasValue) return "Goc gan camera: chua co robot.";
            if (g.Value.ten == "tool0") return "Goc gan camera: tool0 (mat bich).";
            var robot = Station.ActiveStation.ActiveTask.Mechanism;
            TuThe tcp = ChuyenDoiRs.TuMatrix4(robot.GetFlange(0).GlobalMatrix).NghichDao().Nhan(g.Value.goc);
            var (rx, ry, rz) = tcp.GocDo();
            return string.Create(CultureInfo.InvariantCulture,
                $"Goc gan camera: TCP cua '{g.Value.ten}', so voi tool0 = ({tcp.T.X:F2}, {tcp.T.Y:F2}, {tcp.T.Z:F2}) mm, ({rx:F2}, {ry:F2}, {rz:F2}) do (phai khop tframe cua tooldata).");
        }

        static void PhienMoi()
        {
            _thuMucPhien = null;
            _chiSo = 0;
            TriggerDo.DatLaiDem();
            Log("Phien moi: anh tiep theo se vao thu muc moi, so thu tu bat dau tu 1 (dem xung trigger dat lai 0).");
        }

        /// <summary>Chup mot anh. nguon = "nut", "DO" hoac "tu_kiem_tra". Tra ve cac file da ghi (null neu khong chup duoc).</summary>
        public static KetQuaGhi ChupAnh(string nguon)
        {
            var st = Station.ActiveStation;
            if (st == null) { Log("Hay mo station truoc."); return null; }
            if (!_bo.DaMo) _bo.MoCuaSo(st, TieuDe());

            if (_thuMucPhien == null)
            {
                _thuMucPhien = Path.Combine(_ch.ThuMucAnhTuyetDoi(), _ch.Ten + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                _chiSo = 0;
            }

            byte[] png = _bo.Chup(_mh.Rong, _mh.Cao, out TuThe cam, out var kt);
            int chiSo = ++_chiSo;
            string tenGoc = _ch.Ten + "_" + chiSo.ToString("D6", CultureInfo.InvariantCulture);

            var robot = st.ActiveTask?.Mechanism;
            var md = new MetadataAnh
            {
                ChiSo = chiSo,
                TenAnh = tenGoc + ".png",
                Camera = _ch.Ten,
                ThoiGian = DateTime.Now,
                // Simulator.CurrentTime tinh bang MILI GIAY (kiem chung: 20 anh trong 8.6 s thuc, gia tri tang 4176) -> doi ra giay
                ThoiGianMoPhongS = DangMoPhong() ? Simulator.CurrentTime / 1000.0 : (double?)null,
                NguonTrigger = nguon,
                Rong = kt.Width,
                Cao = kt.Height,
                MoHinh = _mh,
                Dist = _ch.Intrinsic.Dist,
                CameraTrongWorld = cam,
                FlangeToCamera = _ch.TuTheFlangeToCamera(),
                CanhBao = new List<string>(_canhBao),
            };
            if (robot != null)
            {
                md.MatBichTrongWorld = ChuyenDoiRs.TuMatrix4(robot.GetFlange(0).GlobalMatrix);
                // Camera co the gan theo TCP cua tool dang chon -> ghi flange_to_camera THUC (mat bich -> camera)
                md.FlangeToCamera = md.MatBichTrongWorld.Value.NghichDao().Nhan(cam);
                md.Robot = robot.Name;
                var q = robot.GetJointValues();
                md.GocKhopDo = Array.ConvertAll(q, r => r * 180 / Math.PI);
            }
            if (kt.Width != _mh.Rong || kt.Height != _mh.Cao)
                md.CanhBao.Add($"Anh render {kt.Width}x{kt.Height} khac cau hinh {_mh.Rong}x{_mh.Cao}");
            if (!_bo.OnDinh)
            {
                md.CanhBao.Add($"Anh chua on dinh sau {_bo.SoLanRender} lan render (2 lan lien tiep van khac nhau)");
                Log("CANH BAO: anh #" + chiSo + " chua on dinh sau " + _bo.SoLanRender + " lan render.");
            }
            // Tu kiem tra: goc nhin thuc te cua khung nhin co dung tu the camera khong
            var (tuThat, vaoThat, fovThat) = _bo.GocNhinThucTe();
            double lechMat = (tuThat - cam.T).Length();
            double lechHuong = ((vaoThat - tuThat).Normalized() - cam.TrucZ).Length();
            // FieldOfView cua RobotStudio = goc NGANG
            if (lechMat > 0.5 || lechHuong > 1e-3 || Math.Abs(fovThat - _mh.FovNgangDo) > 0.01)
            {
                string s = string.Create(CultureInfo.InvariantCulture,
                    $"Goc nhin thuc te lech: mat {tuThat} (lech {lechMat:F2} mm), huong lech {lechHuong:F4}, FOV ngang {fovThat:F3} (can {_mh.FovNgangDo:F3})");
                md.CanhBao.Add(s);
                Log("CANH BAO: " + s);
            }

            var ghi = new GhiThuMuc(_thuMucPhien, _ch.GuiRa.FileGhiXong);
            KetQuaGhi kq = ghi.Ghi(tenGoc, png, md.TaoJson());
            string tMoPhong = md.ThoiGianMoPhongS.HasValue
                ? string.Create(CultureInfo.InvariantCulture, $", t mo phong = {md.ThoiGianMoPhongS:F3} s") : "";
            Log(string.Create(CultureInfo.InvariantCulture,
                $"Anh #{chiSo} ({nguon}) {kt.Width}x{kt.Height}, render {_bo.SoLanRender} lan{(_bo.OnDinh ? " (on dinh)" : "")}, tam an {_bo.SoDoiTuongTamAn} frame/target -> {kq.Png}. Camera tai {cam.T} mm{tMoPhong}"));

            if (_ch.GuiRa.TcpBat) GuiNen(chiSo, kq);
            return kq;
        }

        static void ChayTuKiemTra() =>
            TuKiemTra.Chay(ChupAnh, MoCamera, PhienMoi, () => _bo.Control, _mh, _ch.ThuMucAnhTuyetDoi(), Log);

        static bool DangMoPhong()
        {
            // Khi khong mo phong trang thai la Ready (khong phai Stopped) -> chi tinh Running/Paused
            try { return Simulator.State == SimulationState.Running || Simulator.State == SimulationState.Paused; } catch { return false; }
        }

        /// <summary>Gui TCP o luong nen (khong chan giao dien), bao ket qua ve luong giao dien.</summary>
        static void GuiNen(int chiSo, KetQuaGhi kq)
        {
            var gui = new GuiSocket(_ch.GuiRa.TcpMay, _ch.GuiRa.TcpCong, _ch.GuiRa.TcpChoAckMs);
            string ten = _ch.Ten;
            var gc = _bo.Control;
            Task.Run(() =>
            {
                bool ok = gui.Gui(chiSo, ten, kq, out string tb);
                string s = ok ? $"Anh #{chiSo}: ben nhan da xac nhan (ACK)." : $"Anh #{chiSo}: gui TCP khong thanh cong - {tb}";
                try { if (gc != null && !gc.IsDisposed) gc.BeginInvoke(new Action(() => Log(s))); } catch { }
            });
        }

        static void Log(string s) => Logger.AddMessage(new LogMessage("[Camera ao] " + s));
    }
}

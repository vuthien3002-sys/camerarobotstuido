# Kiến trúc add-in "Camera ảo" (RobotStudio 2026)

```mermaid
flowchart LR
    subgraph RS["RobotStudio 2026 (luồng giao diện)"]
        UI["4. GIAO DIỆN<br/>CameraAoAddin.cs<br/>ribbon, nút, log"]
        CAP["2. CHỤP<br/>BoChup.cs + VeVungNhin.cs<br/>GraphicControl riêng, khóa chuột<br/>ScreenShot(W,H)"]
        SC["Smart Component<br/>CameraAo_CAM1<br/>Chup / DaChup"]
        VC["Controller ảo<br/>RAPID: DO_Chup / DI_DaChup"]
    end
    CFG[("config/CAM1.json<br/>W×H, fx, fy, cx, cy<br/>flange→camera, thư mục, TCP")]
    MOD["1. MÔ HÌNH CAMERA<br/>CameraAo.Model<br/>CauHinhCamera, MoHinhPinhole,<br/>TuThe, MetadataAnh"]
    TR["3. TRUYỀN DỮ LIỆU<br/>CameraAo.Transport<br/>GhiThuMuc (.png .json .done)<br/>GuiSocket (TCP + ACK)"]
    EXT["Bên ngoài<br/>tools/BoNhanAnh"]
    TEST["Unit test<br/>tests/CameraAo.Model.Tests<br/>(không cần RobotStudio)"]

    CFG --> MOD
    UI -- "nút Chụp" --> CAP
    VC -- "Station Logic" --> SC -- "sườn lên Chup" --> CAP
    CAP -- "DaChup" --> SC --> VC
    MOD -- "tư thế camera, FOV" --> CAP
    CAP -- "PNG + tư thế lúc chụp" --> MOD
    MOD -- "JSON metadata" --> TR
    TR -- "thư mục chung + .done" --> EXT
    TR -- "TCP: thông báo → ACK" --> EXT
    TEST -.-> MOD
    TEST -.-> TR
```

| Phần | Project / file | Phụ thuộc RobotStudio? | Trách nhiệm |
|---|---|---|---|
| 1. Mô hình camera | `src/CameraAo.Model` | **Không** | Đọc/kiểm tra cấu hình; pinhole u = fx·X/Z + cx; FOV dọc = 2·atan(H/2fy); tư thế camera = TCP tool đang chọn (không có → mặt bích tool0) × flange→camera; tạo JSON metadata |
| 2. Chụp | `src/CameraAo.Addin/BoChup.cs`, `VeVungNhin.cs` | Có | Đặt góc nhìn từ mô hình (FieldOfView của RobotStudio là góc **ngang**, tính bằng **độ**), ép vẽ lại rồi `ScreenShot(W,H)`; vẽ hình chóp vùng nhìn trong View1 |
| 3. Truyền dữ liệu | `src/CameraAo.Transport` | **Không** | Ghi PNG → JSON → `.done` (ghi file tạm rồi đổi tên); gửi thông báo TCP, chờ `ACK n` |
| 4. Giao diện | `src/CameraAo.Addin/CameraAoAddin.cs` | Có | Ribbon "Camera ảo", nút, trigger, điều phối, log ra Output |
| Bên ngoài | `tools/BoNhanAnh` | Không | Nhận ảnh qua TCP hoặc quét thư mục; kiểm tra file + trường JSON; tổng kết N/N |

**Luồng một lần chụp:** trigger (nút hoặc sườn lên `Chup`) → tính tư thế camera từ TCP tool đang chọn (hoặc mặt bích tool0) + cấu hình → đặt góc nhìn, ép vẽ lại → `ScreenShot(W,H)` → metadata (chỉ số, thời gian mô phỏng, tư thế camera trong World, intrinsic) → ghi thư mục + `.done` → (nền) gửi TCP, chờ ACK → bật `DaChup`.

**Quy ước:** hệ camera giống OpenCV (Z nhìn về trước, Y hướng xuống ảnh); mô hình dùng mm + độ; API RobotStudio dùng mét + radian (riêng `GraphicControl.FieldOfView` dùng độ và là góc **ngang**: đặt 2·atan(W/2fx), góc dọc tự ra 2·atan(H/2fy)).

**Giới hạn đã biết:** camera RobotStudio luôn có tâm ảnh ở giữa (cx = W/2, cy = H/2) và không có méo ống kính → cấu hình khác sẽ bị cảnh báo và ghi vào JSON (`canh_bao`); không mô phỏng độ sâu trường ảnh, nhiễu cảm biến.

**Kiểm chứng calib (v0.6):** 5 quả cầu ở tọa độ World biết trước (giữa + 4 góc ảnh), so tâm đo trên ảnh với phép chiếu pinhole → lệch 0.09–0.22 px (ngưỡng 3 px). Chính phép thử này phát hiện `FieldOfView` là góc **ngang**: bản cũ đặt góc dọc nên ảnh bị phóng W/H = 1.195 lần (lệch ~220 px ở góc ảnh). Xem trước trong cửa sổ camera chỉ vẽ lại khi tư thế camera đổi (trước đây 10 lần/giây làm View1 chậm).

**Tham khảo API:** [ABB.Robotics.RobotStudio.Stations.Camera](https://developercenter.robotstudio.com/api/robotstudio/api/ABB.Robotics.RobotStudio.Stations.Camera.html) — `FieldOfView` "in degrees" (tài liệu không ghi là góc ngang/dọc; góc **ngang** là kết quả kiểm chứng ở trên), `SetView(lookAt, lookFrom, upVec)`, `LockRotate/LockTranslate/LockZoom` (0 = khóa hẳn), mẫu `SyncCamera(cam, true, 0)` + `GraphicControl.Camera = cam`.

**Trigger DO (v0.7, tự nối từ v0.8):** khi mở station và mỗi lần controller ảo chuyển sang Started, `TriggerDo.TuKetNoi` hỏi controller (PC SDK `IOSystem.GetSignal`) có đủ `DO_Chup`/`DI_DaChup` không; có thì tạo Smart Component `CameraAo_CAM1` + 2 kết nối Station Logic nếu còn thiếu, không có thì chỉ báo (không thêm gì vào station). Sườn lên `Chup` → chụp (nguồn `DO`) → `DaChup` = 1; `Chup` về 0 → `DaChup` = 0; chụp lỗi thì không bật `DaChup` (RAPID hết giờ chờ → lộ lỗi, không thiếu ảnh âm thầm). Phép thử: RAPID 20 tư thế (lưới 5×4, `fine`) → 20/20 ảnh, BoNhanAnh 20/20 ACK, tư thế trong JSON khớp log RAPID (sai số ≤ 0.32 mm), không ảnh trùng.

**v0.8:** bỏ nút *Tự kiểm tra* (vẫn chạy bằng biến môi trường `CAMERAAO_TU_KIEM_TRA=1`), *Kết nối trigger* (tự nối) và *Trạng thái trigger* (gộp vào *Thông tin*) và *Lấy vị trí từ frame* (vị trí gắn camera nhập trực tiếp ở `flange_to_camera` trong cấu hình). `thoi_gian_mo_phong_s` trong JSON nay đúng là giây (`Simulator.CurrentTime` của RobotStudio trả mili giây).

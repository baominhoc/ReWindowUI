# ReWindow

Thanh tác vụ nổi cho Windows 10 x64 (từ bản 2004), viết bằng C# và WPF. Bạn có thể ghim ứng dụng, chuyển cửa sổ, chỉnh âm lượng và chuyển chế độ gõ V/E khi dùng GoTiengViet.

## Chạy ứng dụng

Cần .NET Framework 4.8. Chạy hai lệnh sau bằng PowerShell trong thư mục dự án.

```powershell
.\build.cmd
.\out\ReWindow.exe
```

Bấm cụm loa và mạng để mở **Quick settings**. Tại đây, bạn có thể chỉnh độ trong, độ mờ, bật tự chạy khi đăng nhập hoặc ẩn thanh tác vụ Windows.

Nếu thanh tác vụ Windows vẫn ẩn sau khi buộc đóng ReWindow, chạy `.\out\ReWindow.exe --restore-taskbar`.

Chạy `.\test.cmd` để kiểm thử nhanh.

# Fyberrange

Ứng dụng dọn dẹp và sắp xếp tệp cho Windows 10/11. Dữ liệu được xử lý trên máy.

1. Mở `Fyberrange.exe`, bấm **Chọn thư mục…**, rồi bấm **Quét thư mục**. Bạn có thể bật hoặc tắt quét thư mục con và tìm tệp trùng nội dung.
2. Chọn một nhóm bên trái, tìm theo tên hoặc đường dẫn và bấm vào một hàng để xem lý do phân loại. Dùng **Hiện trong Explorer** để kiểm tra tệp ở vị trí gốc.
3. Chọn đuôi tệp ở cạnh nút **Sắp xếp** để chỉ gom định dạng đó, chẳng hạn `.pdf`. Chọn **Tất cả định dạng** để gom các tệp ở cấp ngoài cùng của thư mục đã chọn. Tùy chọn quét thư mục con cho phép xem các tệp bên trong. **Sắp xếp** chỉ di chuyển tệp ở cấp ngoài cùng, kể cả tệp phù hợp đang ẩn bởi bộ lọc hoặc ô tìm kiếm.
4. Bấm **Hoàn tác sắp xếp** để trả các tệp của lượt gần nhất về đúng vị trí. Bạn có thể đóng ứng dụng, mở lại và chọn cùng thư mục để hoàn tác. Bấm tiếp để hoàn tác các lượt cũ hơn sau khi xử lý xong lượt gần nhất.
5. Để dọn vào Thùng rác, đánh dấu các tệp cần bỏ, bấm **Chuyển vào Thùng rác…** rồi kiểm tra danh sách và xác nhận.

| Nhóm | Cách phân loại |
| --- | --- |
| Có thể bỏ | Tệp `.tmp` hoặc `.temp` không được sửa trong ít nhất 7 ngày. |
| Cần xem lại | Bản trùng nội dung, tệp rỗng, tệp tải dở, tệp tạm mới, tệp từ 100 MiB hoặc tệp không được sửa trong ít nhất 365 ngày. |
| Giữ lại | Các tệp còn lại và một bản thuộc mỗi nhóm trùng nội dung. |

Tìm tệp trùng bằng SHA-256 với các tệp khác rỗng có cùng dung lượng. Tệp ẩn, tệp hệ thống và liên kết thư mục được bỏ qua. Sau khi quét, ứng dụng hiện số mục bỏ qua và số lỗi đọc.

Thanh tiến độ xuất hiện ở cuối cửa sổ khi đang xử lý. Lúc quét, ứng dụng cập nhật số tệp tìm thấy. Khi đã biết tổng số, thanh hiển thị số tệp đã xử lý trên tổng số.

Fyberrange cảnh báo và từ chối chọn các vùng được bảo vệ như gốc ổ đĩa, Windows, Program Files, ProgramData, AppData và thư mục khởi động hoặc khôi phục. Khi quét thư mục con, ứng dụng bỏ qua các vùng được bảo vệ, kể cả những thư mục nội bộ như `.git`, `.venv` và `node_modules`. Bạn có thể chọn thư mục dữ liệu như Downloads hoặc Documents.

**Sắp xếp** tạo các thư mục theo loại tệp bên trong `_Da sap xep` và chuyển tệp vào nhóm tương ứng. Nếu đã có tệp cùng tên ở đích, tệp nguồn được giữ nguyên. **Chuyển vào Thùng rác** áp dụng cho ổ đĩa cục bộ cố định. Tệp chuyển thành công có thể được khôi phục từ Thùng rác của Windows.

Hoàn tác dùng lịch sử do bản này lưu trong `_Da sap xep`. Nếu ở vị trí gốc đã có mục cùng tên hoặc tệp đã sắp xếp bị đổi, tool giữ tệp ở nguyên vị trí và báo để bạn kiểm tra. Các thư mục phân loại có thể vẫn còn sau khi tệp đã về vị trí gốc. Những lần sắp xếp bằng bản cũ chưa lưu đường dẫn gốc.

Để biên dịch lại từ mã nguồn, chạy `Build.cmd` trên Windows có .NET Framework 4.x.

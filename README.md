# BaseUnity Foundation

BaseUnity là thư viện cho Unity 6 trở lên. Bắt đầu với **Core** để khởi tạo các dịch vụ dùng chung trong scene. Khi game cần lưu dữ liệu, phát âm thanh hoặc tái sử dụng đối tượng, hãy thêm từng module tương ứng. Phiên bản **0.35.0**.

## Cài Core vào dự án đầu tiên

1. Tại thư mục gốc của dự án Unity đang dùng Git (nơi có `Assets` và `Packages`), thêm base làm submodule.

   ```sh
   git submodule add -b feature/v0.28-modules https://github.com/user12061999/BaseUnity.git Tools/BaseUnity
   ```

   Nếu vừa clone một game đã có submodule, chạy `git submodule update --init --recursive` để lấy phiên bản game đang dùng.

2. Trong cửa sổ **Package Manager** của Unity, chọn **+ → Install package from disk**. Mở đúng file `Tools/BaseUnity/Editor/Modularity/package.json`. Menu **Tools → BaseUnity** sẽ xuất hiện sau khi Unity biên dịch công cụ Editor. [Hướng dẫn cài package cục bộ của Unity](https://docs.unity3d.com/6000.0/Documentation/Manual/upm-ui-local.html)
3. Mở **Tools → BaseUnity → Module Manager**. Với dự án mới, **Core** đã được chọn. Bấm **Preview changes**, kiểm tra danh sách rồi chọn **Apply changes**. Chờ Unity nạp xong package.
4. Mở scene khởi đầu của game, bấm **Create or select bootstrap** rồi lưu scene. Bootstrap là GameObject khởi tạo dịch vụ khi game chạy. Với Core, bạn đã có thể bấm Play mà không cần tạo asset cấu hình.

Nếu chưa thấy menu, kiểm tra lại đường dẫn ở bước 2 và lỗi biên dịch trong Console. Nếu cửa sổ yêu cầu chọn nguồn, bấm **Browse** và chọn thư mục `Tools/BaseUnity` chứa `Modules~/catalog.json`. Dự án đã có bản sao công cụ tại `Assets/Editor/BaseUnityModules` có thể tiếp tục cập nhật bản sao đó và bỏ qua bước 2 để tránh trùng assembly.

## Dùng thử một dịch vụ của Core

Tạo script `FirstTimer.cs` trong `Assets`, gắn vào một GameObject trong scene có bootstrap rồi bấm Play. Sau một giây, Console sẽ hiện “Timer đã chạy”.

```csharp
using BaseUnity.Core;
using BaseUnity.Time;
using UnityEngine;

public sealed class FirstTimer : MonoBehaviour
{
    private TimerService.TimerHandle timer;

    private void Start()
    {
        var timers = ModuleBootstrap.Instance.Services.Get<TimerService>();
        timer = timers.Schedule(1, () => Debug.Log("Timer đã chạy"));
    }

    private void OnDestroy() => timer?.Dispose();
}
```

## Thêm tính năng khi cần

Trong **Choose individual modules**, tìm tên chức năng rồi đánh dấu. Các mục **required** là phần phụ thuộc được chọn tự động. **Add preset** thêm một nhóm tính năng vào lựa chọn hiện tại. Kiểm tra **Preview changes → Apply changes** trước khi quay lại scene.

| Bạn muốn làm gì? | Tìm trong Module Manager |
| --- | --- |
| Lưu tiến độ vào máy | Save |
| Phát nhạc và hiệu ứng âm thanh | Audio |
| Dùng lại đối tượng để giảm tạo và hủy | Pooling |
| Quản lý trạng thái Home, Playing, Win, Lose | Game Flow |

Nếu thêm module có component khởi tạo sau khi đã tạo bootstrap, chọn bootstrap hiện có rồi thêm component tương ứng trong Inspector, ví dụ `SaveModule` cho Save. Khi đưa game lên Git, commit tham chiếu submodule, `Packages/manifest.json`, `Packages/packages-lock.json` và các package đã cài trong `Packages/com.baseunity.*` để đồng đội mở được cùng cấu hình.

## Tra cứu

- [Danh sách module, phụ thuộc, cấu hình và cách cập nhật](Modules~/README.md)
- [Tài liệu dành cho game đang dùng bundle legacy](LEGACY.md)
- [Lịch sử phiên bản](CHANGELOG.md)

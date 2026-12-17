# سامانه حسابداری صندوق قرض‌الحسنه (QardAccounting)

این مخزن شامل هسته دامنه و داده (`Accounting.Core`) به همراه رابط کاربری دسکتاپ مدرن ویندوز (`Accounting.Wpf`) با معماری **MVVM** و طراحی راست‌به‌چپ (**RTL / Fluent Design**) است.

## ساختار پروژه

- `QardAccounting.sln` — فایل Solution شامل هر دو پروژه `Accounting.Core` و `Accounting.Wpf`
- `Accounting.Core/`
  - `Models/Filtering/QueryModels.cs` & `QueryDtos.cs` — مدل‌های استاندارد درخواست و پاسخ سمت سرور (`QueryRequest`, `ColumnFilter`, `SortDescriptor`, `PagedResult<T>`)
  - `Services/AccountingQueryService.cs` — سرویس کوئری سمت سرور شامل صفحه‌بندی (`PageNumber`/`PageSize`)، مرتب‌سازی پویا، فیلترهای ترکیبی چندستونه (`AND`)، محاسبه جمع مبالغ کل نتایج فیلترشده، داشبورد و تراز آزمایشی
- `Accounting.Wpf/` (`net11.0-windows`, مطابق با `net11.0` در `Accounting.Core`)
  - `Styles/` — پالت رنگ، تایپوگرافی فارسی با اعداد جدولی (Tabular Numerals)، آیکون‌های وکتور و استایل‌های Enterprise DataGrid
  - `Controls/` — کنترل‌های قابل استفاده مجدد: `AdvancedFilterBar`، `PaginationControl` و پنل کناری غیرمسدودکننده `SideDrawer`
  - `ViewModels/` — `AuthViewModel`, `MainWindowViewModel`, `DashboardViewModel`, `MembersAndAccountsViewModel`, `LoansAndInstallmentsViewModel`, `AccountingDocumentsViewModel`, `ReportsAndSettingsViewModel`, `AccountsManagementViewModel`
  - `Views/` — پنجره ورود/ثبت‌نام اولیه (`AuthWindow`) و صفحات XAML مرتبط با ۶ بخش اصلی ناوبری (از جمله مدیریت حساب‌های واقعی و مجازی)
  - `Services/` — `AuthService` (ثبت‌نام شخصیت حقوقی/مؤسسه و احراز هویت رمزعبور)، `ReportExportService` (خروجی اکسل `.xlsx`، CSV با BOM و پیش‌نمایش چاپ `FlowDocument`)، `FundContextService` و `NotificationService`

## اجرای پروژه در ویندوز

```powershell
cd QardAccounting
dotnet restore
dotnet build
dotnet run --project Accounting.Wpf\Accounting.Wpf.csproj
```

> **نکته:** در اولین اجرا، فایل پایگاه داده SQLite بدون هیچ داده آزمایشی به‌صورت خودکار در مسیر `%LocalAppData%\QardAccounting\qard_accounting.db` ایجاد شده و پنجره ثبت‌نام برای وارد کردن مشخصات حقوقی مؤسسه/صندوق، ایجاد اختیاری اولین حساب واقعی و تنظیم نام کاربری و رمز عبور نمایش داده می‌شود. در اجراهای بعدی صفحه ورود نمایش داده خواهد شد.

## میانبرهای صفحه‌کلید

- `Ctrl+1` تا `Ctrl+6`: جابجایی سریع بین ۶ بخش اصلی برنامه (شامل مدیریت حساب‌های واقعی و مجازی با `Ctrl+6`)
- `Ctrl+F`: فوکوس مستقیم روی کادر جستجوی سریع
- `Ctrl+N`: باز کردن پنل ثبت جدید (عضو جدید / وام جدید / تراکنش جدید / حساب جدید)
- `F5`: بروزرسانی داده‌های صفحه فعال از پایگاه داده
- `Esc`: بستن پنل کناری (Side Drawer)
- `Tab` / `Enter`: حرکت سریع بین سلول‌های جدول ثبت سند چندردیفی و اعمال فیلترها

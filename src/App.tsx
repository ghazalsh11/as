import React from 'react';
import JSZip from 'jszip';
import { BookOpen, Check, Code2, Copy, Download, FileCode2, FolderTree, Layers, Search } from 'lucide-react';
import { MarkdownViewer } from './components/MarkdownViewer';
import rawDockerfile from '/ABRESAN.Backend/Dockerfile?raw';
import rawContainerfile from '/ABRESAN.Backend/docker/abresan-api.containerfile?raw';
import rawDockerignore from '/ABRESAN.Backend/.dockerignore?raw';
import rawEnvExample from '/ABRESAN.Backend/.env.example?raw';
import rawGitignore from '/ABRESAN.Backend/.gitignore?raw';

// Load all real generated files from /ABRESAN.Backend directly via Vite raw imports.
const rawStandardFiles: Record<string, string> = {
  ...import.meta.glob<string>('/ABRESAN.Backend/**/*', { query: '?raw', import: 'default', eager: true }),
  '/ABRESAN.Backend/Dockerfile': rawDockerfile,
  '/ABRESAN.Backend/docker/abresan-api.containerfile': rawContainerfile,
  '/ABRESAN.Backend/.dockerignore': rawDockerignore,
  '/ABRESAN.Backend/.env.example': rawEnvExample,
  '/ABRESAN.Backend/.gitignore': rawGitignore,
};

interface ProjectFile {
  path: string;
  relativePath: string;
  group: string;
  fileName: string;
  content: string;
  lineCount: number;
  isDoc: boolean;
}

function classifyGroup(relativePath: string): string {
  if (relativePath.endsWith('.md') && !relativePath.includes('/')) return 'مستندات فارسی (Docs)';
  if (relativePath.startsWith('src/ABRESAN.Domain/')) return 'ABRESAN.Domain';
  if (relativePath.startsWith('src/ABRESAN.Application/')) return 'ABRESAN.Application';
  if (relativePath.startsWith('src/ABRESAN.Infrastructure/')) return 'ABRESAN.Infrastructure';
  if (relativePath.startsWith('src/ABRESAN.Api/')) return 'ABRESAN.Api';
  if (relativePath.startsWith('tests/ABRESAN.Tests/')) return 'ABRESAN.Tests';
  return 'ریشه پروژه و Docker';
}

const GROUP_ORDER = [
  'ریشه پروژه و Docker',
  'ABRESAN.Domain',
  'ABRESAN.Application',
  'ABRESAN.Infrastructure',
  'ABRESAN.Api',
  'ABRESAN.Tests',
  'مستندات فارسی (Docs)',
];

const DOC_ORDER = [
  'README.md',
  'ARCHITECTURE.md',
  'DATABASE.md',
  'API_DOCUMENTATION.md',
  'SECURITY.md',
  'DEVELOPMENT_SETUP.md',
  'DEPLOYMENT_WINDOWS.md',
  'ENVIRONMENT_CONFIGURATION.md',
];

const MODULES_STATUS = [
  { order: 1, code: 'IAM', title: 'احراز هویت، نقش‌ها، مجوزها و نشست‌ها', state: 'عملیاتی (نسخه اولیه)', note: 'ورود امن، PBKDF2، JWT + SecurityStamp، Refresh Rotation + Reuse Detection، قفل حساب، Bootstrap سه مدیر کل و دعوت‌نامه.' },
  { order: 2, code: 'EMP', title: 'مدیریت پرونده کارکنان', state: 'عملیاتی (نسخه اولیه)', note: 'شماره پرسنلی یکتا، جداسازی دسترسی بر اساس نقش/واحد، قطع همکاری بدون حذف سوابق و تاریخچه وضعیت.' },
  { order: 3, code: 'ORG', title: 'ساختار سازمانی', state: 'عملیاتی (نسخه اولیه)', note: 'واحدها (Departments)، گروه‌های کاری (WorkGroups) و سمت‌ها (Positions).' },
  { order: 4, code: 'AUD', title: 'ثبت رویدادها و Audit Log', state: 'عملیاتی (نسخه اولیه)', note: 'تغییرناپذیر در API، DbContext و Trigger سطح PostgreSQL به همراه حذف خودکار داده‌های محرمانه.' },
  { order: 5, code: 'SET', title: 'تنظیمات سیستم', state: 'عملیاتی (نسخه اولیه)', note: 'دسترسی انحصاری مدیر کل و مخفی‌سازی کلیدهای محرمانه.' },
  { order: 6, code: 'NTF', title: 'اعلان‌ها و پیامک (OTP)', state: 'قرارداد آماده (بدون درگاه)', note: 'قرارداد IOtpProvider آماده است؛ سرویس پیامکی واقعی متصل نیست و وضعیت NotConfigured گزارش می‌شود.' },
  { order: 7, code: 'ATT', title: 'حضور و غیاب (Attendance)', state: 'عملیاتی (فاز حضور و غیاب)', note: 'ورود/خروج، سیاست شبکه کارخانه و VPN مدیران، همگام‌سازی آفلاین با حذف تکرار، تردد ناقص، درخواست اصلاح و تأیید مدیر کل، ثبت موقت سرپرست و Audit Log. بدون محاسبه ساختگی شیفت/حقوق و بدون بیومتریک جعلی.' },
  { order: 8, code: 'SHF', title: 'مدیریت شیفت‌ها', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'فاقد Endpoint نمایشی؛ با Migration مستقل اضافه خواهد شد.' },
  { order: 9, code: 'LVM', title: 'مرخصی و مأموریت', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'فاقد Endpoint نمایشی در نسخه اولیه.' },
  { order: 10, code: 'OTS', title: 'اضافه‌کاری و کسری کار', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'وابسته به ماژول‌های Attendance و Shift.' },
  { order: 11, code: 'DSC', title: 'انضباط و جرایم', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'فاقد Endpoint نمایشی در نسخه اولیه.' },
  { order: 12, code: 'RWD', title: 'پاداش‌ها', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'فاقد Endpoint نمایشی در نسخه اولیه.' },
  { order: 13, code: 'APL', title: 'اعتراض به جرایم', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'وابسته به ماژول انضباط.' },
  { order: 14, code: 'FAC', title: 'کارخانه و سالن‌ها', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'فاقد Endpoint نمایشی در نسخه اولیه.' },
  { order: 15, code: 'MCH', title: 'ماشین‌آلات و تجهیزات', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'فاقد Endpoint نمایشی در نسخه اولیه.' },
  { order: 16, code: 'OPA', title: 'تخصیص اپراتور به دستگاه', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'وابسته به ماشین‌آلات و کارخانه.' },
  { order: 17, code: 'WSN', title: 'نوبت‌های کاری روی دستگاه', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'وابسته به تردد و ماشین‌آلات.' },
  { order: 18, code: 'RPT', title: 'گزارش‌های تجمیعی', state: 'برنامه‌ریزی‌شده (مرز معماری)', note: 'مجوزهای تفکیکی حسابداری و HR تعریف شده‌اند؛ گزارش‌ها پس از Attendance.' },
  { order: 19, code: 'BKP', title: 'پشتیبان‌گیری و بازیابی', state: 'دستورالعمل عملیاتی', note: 'اسکریپت pg_dump در DEPLOYMENT_WINDOWS.md ارائه شده است.' },
];

const LOCAL_COMMANDS = [
  {
    title: '۱. ساخت فایل تنظیمات محلی بدون رمز پیش‌فرض',
    cmd: 'cd ABRESAN.Backend && cp .env.example .env',
  },
  {
    title: '۲. اجرای PostgreSQL 17 و Backend API با Docker Compose',
    cmd: 'docker compose up --build -d',
  },
  {
    title: '۳. کامپایل کل Solution با .NET 10 SDK',
    cmd: 'dotnet restore ABRESAN.Backend.sln && dotnet build ABRESAN.Backend.sln',
  },
  {
    title: '۴. اجرای تست‌های یکپارچه و امنیتی xUnit (با PostgreSQL مستقل)',
    cmd: 'dotnet test ABRESAN.Backend.sln --verbosity normal',
  },
  {
    title: '۵. تولید اسکریپت SQL Idempotent برای استقرار در سرور کارخانه',
    cmd: 'dotnet ef migrations script --idempotent --project src/ABRESAN.Infrastructure/ABRESAN.Infrastructure.csproj --startup-project src/ABRESAN.Api/ABRESAN.Api.csproj --output migration_prod.sql',
  },
];

type ActiveTab = 'docs' | 'source' | 'roadmap';

export default function App() {
  const files: ProjectFile[] = React.useMemo(() => {
    return Object.entries(rawStandardFiles)
      .map(([path, content]) => {
        const relativePath = path.replace(/^\/ABRESAN\.Backend\//, '');
        const fileName = relativePath.split('/').pop() || relativePath;
        const isDoc = relativePath.endsWith('.md') && !relativePath.includes('/');
        return {
          path,
          relativePath,
          group: classifyGroup(relativePath),
          fileName,
          content,
          lineCount: content.split('\n').length,
          isDoc,
        };
      })
      .sort((a, b) => a.relativePath.localeCompare(b.relativePath));
  }, []);

  const docs = React.useMemo(() => {
    return files
      .filter((f) => f.isDoc)
      .sort((a, b) => {
        const ia = DOC_ORDER.indexOf(a.fileName);
        const ib = DOC_ORDER.indexOf(b.fileName);
        return (ia === -1 ? 99 : ia) - (ib === -1 ? 99 : ib);
      });
  }, [files]);

  const codeFiles = React.useMemo(() => files.filter((f) => !f.isDoc), [files]);

  const [activeTab, setActiveTab] = React.useState<ActiveTab>('docs');
  const [selectedDocPath, setSelectedDocPath] = React.useState<string>(() => docs[0]?.relativePath ?? '');
  const [selectedCodePath, setSelectedCodePath] = React.useState<string>(
    () => codeFiles.find((f) => f.relativePath.endsWith('Program.cs'))?.relativePath ?? codeFiles[0]?.relativePath ?? ''
  );
  const [searchQuery, setSearchQuery] = React.useState('');
  const [copiedKey, setCopiedKey] = React.useState<string | null>(null);
  const [isExportingZip, setIsExportingZip] = React.useState(false);

  const selectedDoc = docs.find((d) => d.relativePath === selectedDocPath) ?? docs[0];
  const selectedCode = codeFiles.find((c) => c.relativePath === selectedCodePath) ?? codeFiles[0];

  const groupedCodeFiles = React.useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    const filtered = q
      ? codeFiles.filter(
          (f) => f.relativePath.toLowerCase().includes(q) || f.group.toLowerCase().includes(q)
        )
      : codeFiles;

    return GROUP_ORDER.filter((g) => g !== 'مستندات فارسی (Docs)')
      .map((group) => ({
        group,
        items: filtered.filter((f) => f.group === group),
      }))
      .filter((g) => g.items.length > 0);
  }, [codeFiles, searchQuery]);

  const totalLines = React.useMemo(() => files.reduce((acc, f) => acc + f.lineCount, 0), [files]);

  const handleCopy = async (key: string, text: string) => {
    try {
      await navigator.clipboard.writeText(text);
      setCopiedKey(key);
      setTimeout(() => setCopiedKey(null), 1800);
    } catch {
      // Clipboard unavailable
    }
  };

  const [zipError, setZipError] = React.useState<string | null>(null);

  const handleDownloadZip = async () => {
    if (isExportingZip) return;
    setIsExportingZip(true);
    setZipError(null);
    try {
      const zip = new JSZip();
      for (const file of files) {
        zip.file(`ABRESAN.Backend/${file.relativePath}`, file.content);
      }

      // Explicitly guarantee Dockerfile and containerfile are always written
      if (!zip.file('ABRESAN.Backend/Dockerfile')) {
        zip.file('ABRESAN.Backend/Dockerfile', rawDockerfile);
      }
      if (!zip.file('ABRESAN.Backend/docker/abresan-api.containerfile')) {
        zip.file('ABRESAN.Backend/docker/abresan-api.containerfile', rawContainerfile);
      }

      const blob = await zip.generateAsync({ type: 'blob' });

      // Re-open the generated ZIP archive and verify both build files are present before saving
      const verifiedZip = await JSZip.loadAsync(blob);
      const dockerEntry = verifiedZip.file('ABRESAN.Backend/Dockerfile');
      const containerfileEntry = verifiedZip.file('ABRESAN.Backend/docker/abresan-api.containerfile');
      if (!dockerEntry || !containerfileEntry) {
        setZipError('خطا در تأیید آرشیو: فایل ساخت Docker در ZIP یافت نشد.');
        return;
      }

      const dockerContent = await dockerEntry.async('string');
      if (!dockerContent.includes('mcr.microsoft.com/dotnet/aspnet:10.0')) {
        setZipError('خطا در تأیید محتوای Dockerfile داخل آرشیو ZIP.');
        return;
      }

      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = 'ABRESAN.Backend.zip';
      document.body.appendChild(link);
      link.click();
      link.remove();
      URL.revokeObjectURL(url);
    } catch {
      setZipError('تولید یا بررسی آرشیو ZIP با خطا مواجه شد.');
    } finally {
      setIsExportingZip(false);
    }
  };

  return (
    <div className="min-h-screen bg-slate-50 text-slate-900">
      {/* Top Bar Contract: 3 clean zones */}
      <header className="sticky top-0 z-20 border-b border-slate-200 bg-white">
        <div className="mx-auto flex max-w-[1440px] items-center justify-between gap-8 px-6 py-3.5">
          <div className="text-base font-bold tracking-tight text-slate-950 whitespace-nowrap shrink-0">
            ABRESAN Factory Backend
          </div>

          <nav className="flex items-center gap-6 text-sm font-medium text-slate-600">
            <button
              type="button"
              onClick={() => setActiveTab('docs')}
              className={`pb-0.5 transition-colors whitespace-nowrap shrink-0 ${
                activeTab === 'docs'
                  ? 'border-b-2 border-slate-900 text-slate-950'
                  : 'hover:text-slate-900'
              }`}
            >
              مستندات فارسی
            </button>
            <button
              type="button"
              onClick={() => setActiveTab('source')}
              className={`pb-0.5 transition-colors whitespace-nowrap shrink-0 ${
                activeTab === 'source'
                  ? 'border-b-2 border-slate-900 text-slate-950'
                  : 'hover:text-slate-900'
              }`}
            >
              سورس کد پروژه
            </button>
            <button
              type="button"
              onClick={() => setActiveTab('roadmap')}
              className={`pb-0.5 transition-colors whitespace-nowrap shrink-0 ${
                activeTab === 'roadmap'
                  ? 'border-b-2 border-slate-900 text-slate-950'
                  : 'hover:text-slate-900'
              }`}
            >
              ماژول‌ها و دستورهای اجرا
            </button>
          </nav>

          <button
            type="button"
            onClick={handleDownloadZip}
            disabled={isExportingZip}
            className="inline-flex items-center gap-2 rounded-lg bg-slate-900 px-4 py-2 text-xs font-medium text-white transition-colors hover:bg-slate-800 disabled:opacity-60 whitespace-nowrap shrink-0"
          >
            <Download className="h-3.5 w-3.5" />
            <span>{isExportingZip ? 'در حال ساخت ZIP...' : 'دانلود ZIP کامل (شامل Dockerfile)'}</span>
          </button>
        </div>
      </header>

      <main className="mx-auto max-w-[1440px] px-6 py-6">
        {zipError && (
          <div className="mb-4 rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-xs font-medium text-red-800">
            {zipError}
          </div>
        )}
        {/* Transparent Environment & Delivery Notice */}
        <section className="mb-6 rounded-lg border border-amber-200 bg-amber-50/70 p-4">
          <div className="flex flex-col justify-between gap-3 lg:flex-row lg:items-center">
            <div className="space-y-1">
              <h1 className="text-sm font-semibold text-amber-950">
                تحویل سورس کد مستقل ASP.NET Core (.NET 10 LTS) — بدون شبیه‌سازی یا جایگزین نمایشی
              </h1>
              <p className="text-xs leading-6 text-amber-900">
                سورس کد کامل و مستقل پروژه در مسیر <code dir="ltr" className="font-mono font-semibold">/ABRESAN.Backend/</code> ایجاد شده است.
                محیط اجرای فعلی فاقد <code dir="ltr" className="font-mono">.NET 10 SDK</code>، <code dir="ltr" className="font-mono">Docker</code> و <code dir="ltr" className="font-mono">PostgreSQL</code> است؛
                بنابراین دستورهای <code dir="ltr" className="font-mono">dotnet build</code> و <code dir="ltr" className="font-mono">dotnet test</code> در این محیط اجرا نشده‌اند و این صفحه صرفاً مرورگر خواندنی فایل‌های واقعی تولیدشده است.
              </p>
            </div>
            <div className="flex items-center gap-3 text-xs text-amber-950 tabular-nums whitespace-nowrap shrink-0">
              <span>{files.length} فایل واقعی</span>
              <span aria-hidden="true">·</span>
              <span>{codeFiles.length} فایل کد و پیکربندی</span>
              <span aria-hidden="true">·</span>
              <span>{docs.length} سند فارسی</span>
              <span aria-hidden="true">·</span>
              <span>{totalLines.toLocaleString('fa-IR')} خط</span>
            </div>
          </div>
        </section>

        {/* TAB 1: PERSIAN DOCUMENTATION */}
        {activeTab === 'docs' && (
          <div className="grid grid-cols-1 gap-6 lg:grid-cols-[280px_minmax(0,1fr)]">
            <aside className="h-fit rounded-lg border border-slate-200 bg-white p-4">
              <div className="mb-3 flex items-center gap-2 text-xs font-semibold text-slate-500">
                <BookOpen className="h-4 w-4 text-slate-400" />
                <span>مستندات تحویلی پروژه</span>
              </div>
              <nav className="space-y-1">
                {docs.map((doc) => {
                  const active = doc.relativePath === selectedDoc?.relativePath;
                  return (
                    <button
                      key={doc.relativePath}
                      type="button"
                      onClick={() => setSelectedDocPath(doc.relativePath)}
                      className={`flex w-full items-center justify-between rounded-md px-3 py-2 text-right text-xs transition-colors ${
                        active
                          ? 'bg-slate-900 font-medium text-white'
                          : 'text-slate-700 hover:bg-slate-100 hover:text-slate-950'
                      }`}
                    >
                      <span dir="ltr" className="truncate font-mono">
                        {doc.fileName}
                      </span>
                      <span className={`tabular-nums text-[11px] ${active ? 'text-slate-300' : 'text-slate-400'}`}>
                        {doc.lineCount}
                      </span>
                    </button>
                  );
                })}
              </nav>
            </aside>

            <section className="rounded-lg border border-slate-200 bg-white p-6 sm:p-8">
              {selectedDoc ? (
                <>
                  <div className="mb-6 flex items-center justify-between border-b border-slate-200 pb-4">
                    <div className="flex items-center gap-2 text-xs text-slate-500">
                      <span dir="ltr" className="font-mono font-medium text-slate-900">
                        ABRESAN.Backend/{selectedDoc.relativePath}
                      </span>
                      <span aria-hidden="true">·</span>
                      <span className="tabular-nums">{selectedDoc.lineCount} خط</span>
                    </div>
                    <button
                      type="button"
                      onClick={() => handleCopy(selectedDoc.relativePath, selectedDoc.content)}
                      className="inline-flex items-center gap-1.5 rounded-md border border-slate-200 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 transition-colors hover:bg-slate-50 whitespace-nowrap shrink-0"
                    >
                      {copiedKey === selectedDoc.relativePath ? (
                        <Check className="h-3.5 w-3.5 text-emerald-700" />
                      ) : (
                        <Copy className="h-3.5 w-3.5" />
                      )}
                      <span>{copiedKey === selectedDoc.relativePath ? 'کپی شد' : 'کپی متن سند'}</span>
                    </button>
                  </div>
                  <MarkdownViewer content={selectedDoc.content} />
                </>
              ) : (
                <p className="text-sm text-slate-500">سندی برای نمایش یافت نشد.</p>
              )}
            </section>
          </div>
        )}

        {/* TAB 2: REAL SOURCE CODE INSPECTOR */}
        {activeTab === 'source' && (
          <div className="grid grid-cols-1 gap-6 lg:grid-cols-[320px_minmax(0,1fr)]">
            <aside className="rounded-lg border border-slate-200 bg-white p-4">
              <div className="mb-3 flex items-center gap-2 text-xs font-semibold text-slate-500">
                <FolderTree className="h-4 w-4 text-slate-400" />
                <span>ساختار Modular Monolith</span>
              </div>

              <div className="relative mb-4">
                <Search className="pointer-events-none absolute right-3 top-2.5 h-3.5 w-3.5 text-slate-400" />
                <input
                  type="text"
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                  placeholder="جستجو در نام فایل یا لایه..."
                  className="w-full rounded-md border border-slate-200 bg-slate-50 py-2 pr-9 pl-3 text-xs text-slate-900 placeholder:text-slate-400 focus:border-slate-400 focus:bg-white focus:outline-none"
                />
              </div>

              <div className="max-h-[68vh] space-y-5 overflow-y-auto pl-1">
                {groupedCodeFiles.map(({ group, items }) => (
                  <div key={group}>
                    <div className="mb-1.5 flex items-center justify-between px-1 text-[11px] font-semibold text-slate-500">
                      <span dir="ltr" className="font-mono">
                        {group}
                      </span>
                      <span className="tabular-nums">{items.length}</span>
                    </div>
                    <div className="space-y-0.5">
                      {items.map((file) => {
                        const active = file.relativePath === selectedCode?.relativePath;
                        return (
                          <button
                            key={file.relativePath}
                            type="button"
                            onClick={() => setSelectedCodePath(file.relativePath)}
                            className={`flex w-full items-center justify-between gap-2 rounded-md px-2.5 py-1.5 text-left text-xs transition-colors ${
                              active
                                ? 'bg-slate-900 font-medium text-white'
                                : 'text-slate-700 hover:bg-slate-100 hover:text-slate-950'
                            }`}
                          >
                            <span dir="ltr" className="flex min-w-0 items-center gap-1.5 truncate font-mono">
                              <FileCode2 className={`h-3.5 w-3.5 shrink-0 ${active ? 'text-slate-300' : 'text-slate-400'}`} />
                              <span className="truncate">{file.fileName}</span>
                            </span>
                            <span className={`tabular-nums text-[11px] shrink-0 ${active ? 'text-slate-300' : 'text-slate-400'}`}>
                              {file.lineCount}
                            </span>
                          </button>
                        );
                      })}
                    </div>
                  </div>
                ))}

                {groupedCodeFiles.length === 0 && (
                  <p className="py-6 text-center text-xs text-slate-500">
                    هیچ فایلی مطابق عبارت جستجو یافت نشد.
                  </p>
                )}
              </div>
            </aside>

            <section className="overflow-hidden rounded-lg border border-slate-200 bg-white">
              {selectedCode ? (
                <>
                  <div className="flex flex-wrap items-center justify-between gap-3 border-b border-slate-200 bg-slate-50 px-5 py-3">
                    <div className="flex items-center gap-2 text-xs text-slate-600">
                      <Code2 className="h-4 w-4 text-slate-500" />
                      <span dir="ltr" className="font-mono font-medium text-slate-950">
                        ABRESAN.Backend/{selectedCode.relativePath}
                      </span>
                      <span aria-hidden="true">·</span>
                      <span className="tabular-nums">{selectedCode.lineCount} خط</span>
                    </div>
                    <button
                      type="button"
                      onClick={() => handleCopy(selectedCode.relativePath, selectedCode.content)}
                      className="inline-flex items-center gap-1.5 rounded-md border border-slate-200 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 transition-colors hover:bg-slate-100 whitespace-nowrap shrink-0"
                    >
                      {copiedKey === selectedCode.relativePath ? (
                        <Check className="h-3.5 w-3.5 text-emerald-700" />
                      ) : (
                        <Copy className="h-3.5 w-3.5" />
                      )}
                      <span>{copiedKey === selectedCode.relativePath ? 'کپی شد' : 'کپی سورس'}</span>
                    </button>
                  </div>

                  <div className="max-h-[72vh] overflow-auto bg-slate-950 p-4">
                    <table dir="ltr" className="w-full border-collapse font-mono text-[12.5px] leading-6 text-slate-200">
                      <tbody>
                        {selectedCode.content.split('\n').map((line, i) => (
                          <tr key={i} className="hover:bg-slate-900/80">
                            <td className="w-12 select-none pr-4 text-right align-top text-slate-500 tabular-nums">
                              {i + 1}
                            </td>
                            <td className="whitespace-pre text-slate-100">{line || ' '}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </>
              ) : (
                <div className="p-8 text-sm text-slate-500">فایلی انتخاب نشده است.</div>
              )}
            </section>
          </div>
        )}

        {/* TAB 3: 19 MODULES & EXECUTION COMMANDS */}
        {activeTab === 'roadmap' && (
          <div className="space-y-6">
            <section className="rounded-lg border border-slate-200 bg-white p-6">
              <div className="mb-4 flex items-center justify-between border-b border-slate-200 pb-3">
                <div className="flex items-center gap-2">
                  <Layers className="h-4 w-4 text-slate-500" />
                  <h2 className="text-base font-semibold text-slate-950">
                    وضعیت شفاف ۱۹ ماژول هسته مرکزی آبرسان
                  </h2>
                </div>
                <div className="text-xs text-slate-500 tabular-nums">
                  ۵ عملیاتی · ۲ قرارداد پایه · ۱۲ مرز معماری
                </div>
              </div>

              <div className="overflow-x-auto">
                <table className="w-full border-collapse text-right text-xs sm:text-[13px]">
                  <thead className="border-b border-slate-200 bg-slate-50 text-slate-600">
                    <tr>
                      <th className="px-3 py-2.5 font-semibold">#</th>
                      <th className="px-3 py-2.5 font-semibold">کد</th>
                      <th className="px-3 py-2.5 font-semibold">ماژول</th>
                      <th className="px-3 py-2.5 font-semibold">وضعیت واقعی</th>
                      <th className="px-3 py-2.5 font-semibold">توضیحات فنی</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100">
                    {MODULES_STATUS.map((m) => (
                      <tr key={m.code} className="hover:bg-slate-50/70">
                        <td className="px-3 py-2.5 text-slate-500 tabular-nums">{m.order}</td>
                        <td dir="ltr" className="px-3 py-2.5 text-right font-mono font-medium text-slate-900">
                          {m.code}
                        </td>
                        <td className="px-3 py-2.5 font-medium text-slate-900 whitespace-nowrap">{m.title}</td>
                        <td
                          className={`px-3 py-2.5 font-medium whitespace-nowrap ${
                            m.state.startsWith('عملیاتی')
                              ? 'text-emerald-700'
                              : m.state.startsWith('قرارداد') || m.state.startsWith('مرز معماری +')
                              ? 'text-amber-700'
                              : 'text-slate-500'
                          }`}
                        >
                          {m.state}
                        </td>
                        <td className="px-3 py-2.5 leading-6 text-slate-600">{m.note}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </section>

            <section className="rounded-lg border border-slate-200 bg-white p-6">
              <h2 className="mb-4 border-b border-slate-200 pb-3 text-base font-semibold text-slate-950">
                دستورهای واقعی Build، Migration و Test در محیط دارای .NET 10 SDK و Docker
              </h2>
              <div className="space-y-4">
                {LOCAL_COMMANDS.map((item) => (
                  <div key={item.title} className="rounded-lg border border-slate-200 bg-slate-50 p-4">
                    <div className="mb-2 flex items-center justify-between gap-4">
                      <span className="text-xs font-semibold text-slate-800">{item.title}</span>
                      <button
                        type="button"
                        onClick={() => handleCopy(item.title, item.cmd)}
                        className="inline-flex items-center gap-1.5 rounded border border-slate-200 bg-white px-2.5 py-1 text-xs text-slate-700 transition-colors hover:bg-slate-100 whitespace-nowrap shrink-0"
                      >
                        {copiedKey === item.title ? (
                          <Check className="h-3.5 w-3.5 text-emerald-700" />
                        ) : (
                          <Copy className="h-3.5 w-3.5" />
                        )}
                        <span>{copiedKey === item.title ? 'کپی شد' : 'کپی دستور'}</span>
                      </button>
                    </div>
                    <pre dir="ltr" className="overflow-x-auto rounded bg-slate-950 px-3.5 py-2.5 font-mono text-xs text-slate-100">
                      <code>{item.cmd}</code>
                    </pre>
                  </div>
                ))}
              </div>
            </section>
          </div>
        )}
      </main>
    </div>
  );
}

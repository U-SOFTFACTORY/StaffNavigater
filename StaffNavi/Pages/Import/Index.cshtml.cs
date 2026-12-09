using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Import
{
    public class IndexModel(LaborRepository repo, LaborService labor, CsvImportService importer, DemoSeeder seeder) : PageModel
    {
        // スタッフ全データCSVは約1万人で13MBほどになるため、余裕をもって20MBまでとする
        private const long MaxFileSize = 20 * 1024 * 1024;

        public List<ImportBatch> Batches { get; private set; } = [];
        public HashSet<string> EffectiveIds { get; private set; } = [];
        public List<ImportStatus> Status { get; private set; } = [];

        public void OnGet()
        {
            Status = labor.GetImportStatus();
            Batches = repo.GetBatches().OrderByDescending(b => b.ImportedAt).ToList();
            EffectiveIds = labor.GetEffectiveBatchIds();
        }

        public async Task<IActionResult> OnPostUploadAsync(IFormFile? file, string? month)
        {
            if (file == null || file.Length == 0)
            {
                TempData["Error"] = "取り込むCSVファイルを選択してください。";
                return RedirectToPage();
            }
            if (file.Length > MaxFileSize)
            {
                TempData["Error"] = "ファイルサイズが大きすぎます（20MBまで）。";
                return RedirectToPage();
            }
            if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "CSVファイル（.csv）を選択してください。";
                return RedirectToPage();
            }

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream);
            var pending = importer.Parse(file.FileName, stream.ToArray(), User.Identity?.Name ?? "", string.IsNullOrEmpty(month) ? null : month);
            repo.SavePending(pending);
            return RedirectToPage("/Import/Preview", new { token = pending.Token });
        }

        /// <summary>
        /// 賃金台帳CSVのサンプル（デモの架空スタッフ。本システムで計算した1年分を、スタッフナビゲーターの賃金台帳CSVと同じ61項目で出力）
        /// </summary>
        private FileContentResult SampleLedger()
        {
            var year = labor.GetYears().FirstOrDefault(y => y <= Clock.Now.Year, Clock.Now.Year);
            var months = labor.GetLedgerBook(year, source: LedgerSource.Calculated)
                .OrderBy(x => x.Key.PadLeft(8, '0'))
                .SelectMany(x => x.Value.Where(c => c != null).Select(c => c!))
                .ToList();
            var rows = new List<IEnumerable<object?>> { StaffNavigatorFormat.LedgerCsvHeaders[..^1] };
            rows.AddRange(months.Select(c => StaffNavigatorFormat.CsvRowFor(c, false)));
            return File(StaffNavigatorFormat.ToShiftJis(CsvText.Write(rows)), "text/csv", $"賃金台帳_{year}_サンプル.csv");
        }

        public IActionResult OnGetSample(string kind) => kind switch
        {
            "staff" => File(DemoSeeder.SampleStaffCsv(), "text/csv", "staff 全データ_サンプル.csv"),
            "payroll" => File(seeder.SamplePayrollCsv(), "text/csv", DemoSeeder.SamplePayrollFileName),
            "conditions" => File(seeder.SampleConditionsCsv(), "text/csv", DemoSeeder.SampleConditionsFileName),
            "insurance" => File(seeder.SampleInsuranceCsv(), "text/csv", DemoSeeder.SampleInsuranceFileName),
            "ledger" => SampleLedger(),
            _ => File(DemoSeeder.SampleTimesheetCsv(), "text/csv", DemoSeeder.SampleTimesheetFileName),
        };
    }
}

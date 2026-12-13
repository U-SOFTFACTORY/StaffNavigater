using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Import
{
    public class IndexModel(LaborRepository repo, LaborService labor, CsvImportService importer) : PageModel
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

    }
}

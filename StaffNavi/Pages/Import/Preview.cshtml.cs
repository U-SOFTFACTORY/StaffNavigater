using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Import
{
    public class PreviewModel(LaborRepository repo, CsvImportService importer, LaborService labor) : PageModel
    {
        public PendingImport Pending { get; private set; } = new();

        /// <summary>タイムシートの場合：取り込んだ場合の勤務表（賃金の計算・要確認を含む）のうち、このファイルに含まれるスタッフ</summary>
        public List<StaffMonth> WagePreview { get; private set; } = [];

        public MonthView? PreviewView { get; private set; }

        /// <summary>入力結果一覧の場合：取込前後の賃金（スタッフごと）</summary>
        public List<(StaffMonth? Before, StaffMonth After)> ConditionPreview { get; private set; } = [];

        /// <summary>月別社会保険料一覧の場合：本システムの計算との照合</summary>
        public List<InsuranceCheckRow>? InsuranceCheck { get; private set; }

        public IActionResult OnGet(string token)
        {
            var pending = repo.GetPending(token);
            if (pending == null)
            {
                TempData["Error"] = "取込確認中のデータが見つかりません。もう一度ファイルを選択してください。";
                return RedirectToPage("/Import/Index");
            }
            Pending = pending;
            if (pending.Kind == ImportKind.Attendance && pending.TargetMonth != null && pending.CanCommit)
            {
                // 取込前に、取り込んだ場合の賃金を計算して表示する（保存はしない）
                PreviewView = labor.Build(pending.TargetMonth, pending);
                var employees = pending.Data.Records.Select(r => r.EmployeeNo).ToHashSet();
                WagePreview = PreviewView.Staff.Where(s => employees.Contains(s.Staff.EmployeeNo)).ToList();
            }
            else if (pending.Kind == ImportKind.Conditions && pending.TargetMonth != null && pending.CanCommit && labor.GetMonths().Contains(pending.TargetMonth))
            {
                var before = labor.Build(pending.TargetMonth).Staff.ToDictionary(s => s.Staff.EmployeeNo);
                PreviewView = labor.Build(pending.TargetMonth, pending);
                var employees = pending.Data.Conditions.Select(c => c.EmployeeNo).ToHashSet();
                ConditionPreview = PreviewView.Staff.Where(s => employees.Contains(s.Staff.EmployeeNo)).Select(s => (before.GetValueOrDefault(s.Staff.EmployeeNo), s)).ToList();
            }
            else if (pending.Kind == ImportKind.Insurance && pending.TargetMonth != null && pending.CanCommit)
            {
                InsuranceCheck = labor.GetInsuranceCheck(pending.TargetMonth, pending);
            }
            return Page();
        }

        public IActionResult OnPostCommit(string token)
        {
            var pending = repo.GetPending(token);
            if (pending == null || !pending.CanCommit)
            {
                TempData["Error"] = "取込できないデータです。内容を確認してください。";
                return RedirectToPage("/Import/Index");
            }
            var batch = importer.Commit(pending, User.Identity?.Name ?? "");
            repo.DeletePending(token);
            TempData["Message"] = $"「{batch.FileName}」を取り込みました（{batch.RowCount}件）。";
            if (batch.Kind == ImportKind.Attendance)
            {
                return RedirectToPage("/Timesheet/Index", new { month = batch.TargetMonth });
            }
            if (batch.Kind == ImportKind.Conditions)
            {
                return RedirectToPage("/Masters/Index", new { tab = "conditions", month = batch.TargetMonth });
            }
            if (batch.Kind == ImportKind.Insurance)
            {
                return RedirectToPage("/Masters/Index", new { tab = "check", month = batch.TargetMonth });
            }
            if (batch.Kind == ImportKind.Ledger)
            {
                return RedirectToPage("/Ledger/Index", new { year = int.Parse(batch.TargetMonth![..4]), source = "ledger" });
            }
            if (batch.Kind == ImportKind.Payroll)
            {
                return RedirectToPage("/Ledger/Index", new { year = int.Parse(batch.TargetMonth![..4]) });
            }
            return RedirectToPage("/Import/Index");
        }

        public IActionResult OnPostCancel(string token)
        {
            repo.DeletePending(token);
            TempData["Message"] = "取込を中止しました。";
            return RedirectToPage("/Import/Index");
        }
    }
}

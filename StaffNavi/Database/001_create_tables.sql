-- =====================================================================
-- staffnav（労務資料支援）テーブル定義  001：初版
--
-- 対象：MariaDB 11.4（本番）／MariaDB 10.4（開発のXAMPP）／MySQL 8 のいずれでも動く書き方
-- 実行：管理用ユーザー（staffnavi_admin）で staffnavi DB に対して実行する
--   "C:\Program Files\MariaDB 11.4\bin\mariadb.exe" -u staffnavi_admin -p -h 127.0.0.1 -P 3307 staffnavi < 001_create_tables.sql
--
-- 方針
--   ・今の JSON ファイル（App_Data）を 1対1 でテーブルに置き換える（画面・計算のコードは変えない）
--   ・取込データ（CSVの原本）は取込ID（batch_id）ごとに保持し、取込後は変更しない
--   ・CSVの全項目を持つもの（給与計算書・賃金台帳・入力結果一覧）は、検索に使う列だけを列にし、残りは JSON 列に入れる
--   ・列挙値（ImportKind・DayKind など）は、今の JSON と同じく名前の文字列で保存する（読みやすさ優先）
--   ・日時は日本時間（DATETIME(3)）で保存する
-- =====================================================================

USE staffnavi;
SET NAMES utf8mb4;

-- ---------------------------------------------------------------------
-- 設定・バージョン（settings.json／advance-settings.json／version.json）
-- name：'labor'＝計算設定、'advance'＝速払設定、'version'＝データの版
-- ---------------------------------------------------------------------
CREATE TABLE app_settings (
    name        VARCHAR(50)  NOT NULL,
    value       JSON         NOT NULL,
    updated_at  DATETIME(3)  NOT NULL,
    PRIMARY KEY (name)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='設定';

-- ---------------------------------------------------------------------
-- ログインユーザー（今は appsettings.json の Demo:Users。本番用に DB へ移す）
-- パスワードはハッシュ（ASP.NET Core の PasswordHasher）で保存し、平文は持たない
-- ---------------------------------------------------------------------
CREATE TABLE app_users (
    login_id       VARCHAR(50)   NOT NULL,
    name           VARCHAR(100)  NOT NULL,
    role           VARCHAR(50)   NOT NULL,
    password_hash  VARCHAR(255)  NOT NULL,
    active         TINYINT(1)    NOT NULL DEFAULT 1,
    failed_count   INT           NOT NULL DEFAULT 0,
    locked_until   DATETIME(3)   NULL,
    last_login_at  DATETIME(3)   NULL,
    created_at     DATETIME(3)   NOT NULL,
    updated_at     DATETIME(3)   NOT NULL,
    PRIMARY KEY (login_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='ログインユーザー';

-- ---------------------------------------------------------------------
-- 操作ログ（logs.json。今は最新3,000件だけ残しているが、DBでは全件残す）
-- ---------------------------------------------------------------------
CREATE TABLE operation_logs (
    id        BIGINT        NOT NULL AUTO_INCREMENT,
    logged_at DATETIME(3)   NOT NULL,
    user_id   VARCHAR(50)   NOT NULL,
    category  VARCHAR(50)   NOT NULL,
    message   TEXT          NOT NULL,
    PRIMARY KEY (id),
    KEY ix_operation_logs_at (logged_at),
    KEY ix_operation_logs_category (category, logged_at)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='操作ログ';

-- =====================================================================
-- マスタ
-- =====================================================================

-- 最低賃金（master-minimum-wages.json）
CREATE TABLE minimum_wages (
    prefecture      VARCHAR(10)  NOT NULL,
    fiscal_year     INT          NOT NULL,
    amount          INT          NOT NULL,
    effective_date  DATE         NOT NULL,
    PRIMARY KEY (prefecture, fiscal_year)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='地域別最低賃金';

-- 社会保険料率（master-insurance-rates.json。率は労使合計。例：0.0162＝1.62%）
CREATE TABLE insurance_rates (
    fiscal_year               INT           NOT NULL,
    apply_from                DATE          NOT NULL,
    care_rate                 DECIMAL(8,6)  NOT NULL,
    child_support_rate        DECIMAL(8,6)  NOT NULL,
    pension_rate              DECIMAL(8,6)  NOT NULL,
    employment_rate           DECIMAL(8,6)  NOT NULL COMMENT '雇用保険（本人）',
    employment_employer_rate  DECIMAL(8,6)  NOT NULL COMMENT '雇用保険（事業主）',
    PRIMARY KEY (fiscal_year)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='社会保険料率（年度別）';

-- 健康保険料率（都道府県別。InsuranceRates.HealthRates）
CREATE TABLE insurance_health_rates (
    fiscal_year  INT           NOT NULL,
    prefecture   VARCHAR(10)   NOT NULL,
    rate         DECIMAL(8,6)  NOT NULL,
    PRIMARY KEY (fiscal_year, prefecture),
    CONSTRAINT fk_health_rates_year FOREIGN KEY (fiscal_year) REFERENCES insurance_rates (fiscal_year) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='健康保険料率（都道府県別）';

-- エリア設定（master-areas.json。都道府県 → 計算に使う支部名）
CREATE TABLE area_map (
    prefecture  VARCHAR(10)  NOT NULL,
    area_name   VARCHAR(20)  NOT NULL,
    PRIMARY KEY (prefecture)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='エリア設定';

-- 受注（orders.json）
CREATE TABLE work_orders (
    order_no         VARCHAR(10)   NOT NULL,
    name             VARCHAR(200)  NOT NULL DEFAULT '',
    client           VARCHAR(200)  NOT NULL DEFAULT '',
    workplace        VARCHAR(200)  NOT NULL DEFAULT '',
    address          VARCHAR(300)  NOT NULL DEFAULT '',
    area             VARCHAR(50)   NOT NULL DEFAULT '',
    job_description  VARCHAR(300)  NOT NULL DEFAULT '',
    shift_name       VARCHAR(50)   NOT NULL DEFAULT '',
    shift_start      INT           NOT NULL DEFAULT 0   COMMENT '所定の始業（0:00からの分）',
    shift_end        INT           NOT NULL DEFAULT 0   COMMENT '所定の終業（分。翌日は1440超）',
    standard_minutes INT           NOT NULL DEFAULT 480,
    hourly_wage      INT           NOT NULL DEFAULT 0,
    commute_per_day  INT           NOT NULL DEFAULT 0,
    PRIMARY KEY (order_no)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='受注';

-- =====================================================================
-- 取込（batches.json／batches/{id}.json）
-- =====================================================================

-- 取込履歴
CREATE TABLE import_batches (
    id             VARCHAR(40)   NOT NULL,
    kind           VARCHAR(20)   NOT NULL COMMENT 'Attendance/Staff/Payroll/Conditions/Insurance/Ledger',
    file_name      VARCHAR(255)  NOT NULL,
    sha256         CHAR(64)      NOT NULL,
    encoding       VARCHAR(20)   NOT NULL,
    imported_at    DATETIME(3)   NOT NULL,
    imported_by    VARCHAR(50)   NOT NULL,
    target_month   CHAR(7)       NULL     COMMENT 'yyyy-MM（タイムシート：就業月、給与計算書：支給月）',
    row_count      INT           NOT NULL DEFAULT 0,
    warning_count  INT           NOT NULL DEFAULT 0,
    PRIMARY KEY (id),
    KEY ix_import_batches_kind (kind, imported_at),
    KEY ix_import_batches_sha (sha256)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='取込履歴';

-- 取込に含まれる月（ImportBatch.Months。取込状況の表示用）
CREATE TABLE import_batch_months (
    batch_id  VARCHAR(40)  NOT NULL,
    month     CHAR(7)      NOT NULL,
    PRIMARY KEY (batch_id, month),
    KEY ix_import_batch_months_month (month),
    CONSTRAINT fk_batch_months FOREIGN KEY (batch_id) REFERENCES import_batches (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='取込の対象月';

-- 取込に含まれる受注番号（ImportBatch.OrderNos）
CREATE TABLE import_batch_orders (
    batch_id  VARCHAR(40)  NOT NULL,
    order_no  VARCHAR(10)  NOT NULL,
    PRIMARY KEY (batch_id, order_no),
    CONSTRAINT fk_batch_orders FOREIGN KEY (batch_id) REFERENCES import_batches (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='取込の受注番号';

-- 取込時のエラー・警告（BatchData.Issues）
CREATE TABLE import_issues (
    batch_id     VARCHAR(40)   NOT NULL,
    seq          INT           NOT NULL,
    line_no      INT           NOT NULL,
    level        VARCHAR(10)   NOT NULL COMMENT 'エラー／警告',
    employee_no  VARCHAR(10)   NULL,
    issue_date   DATE          NULL,
    message      TEXT          NOT NULL,
    PRIMARY KEY (batch_id, seq),
    CONSTRAINT fk_issues_batch FOREIGN KEY (batch_id) REFERENCES import_batches (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='取込のエラー・警告';

-- タイムシート（BatchData.Records。原本。月に数万行）
CREATE TABLE import_attendance (
    batch_id       VARCHAR(40)  NOT NULL,
    line_no        INT          NOT NULL,
    employee_no    VARCHAR(10)  NOT NULL,
    order_no       VARCHAR(10)  NOT NULL,
    work_date      DATE         NOT NULL,
    data_no        INT          NOT NULL DEFAULT 1,
    status         VARCHAR(20)  NOT NULL DEFAULT '' COMMENT '出欠状況（CSVの値そのまま）',
    kind           VARCHAR(20)  NOT NULL            COMMENT 'DayKind',
    start_min      INT          NULL,
    end_min        INT          NULL,
    break_minutes  INT          NOT NULL DEFAULT 0,
    PRIMARY KEY (batch_id, line_no),
    KEY ix_attendance_staff (employee_no, work_date),
    CONSTRAINT fk_attendance_batch FOREIGN KEY (batch_id) REFERENCES import_batches (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='タイムシート（原本）';

-- スタッフ情報（BatchData.Staff。現在のスタッフ＝最新のスタッフ取込）
CREATE TABLE import_staff (
    batch_id                  VARCHAR(40)   NOT NULL,
    employee_no               VARCHAR(10)   NOT NULL,
    name                      VARCHAR(100)  NOT NULL DEFAULT '',
    kana                      VARCHAR(100)  NOT NULL DEFAULT '',
    gender                    VARCHAR(10)   NOT NULL DEFAULT '',
    birth_date                DATE          NULL,
    category                  VARCHAR(50)   NOT NULL DEFAULT '' COMMENT 'ｽﾀｯﾌ区分',
    employment_form           VARCHAR(50)   NOT NULL DEFAULT '',
    hire_date                 DATE          NULL,
    retired                   TINYINT(1)    NOT NULL DEFAULT 0,
    retire_date               DATE          NULL,
    health_insured            TINYINT(1)    NOT NULL DEFAULT 0,
    health_grade              INT           NOT NULL DEFAULT 0,
    pension_insured           TINYINT(1)    NOT NULL DEFAULT 0,
    pension_grade             INT           NOT NULL DEFAULT 0,
    care_insured              TINYINT(1)    NOT NULL DEFAULT 0,
    employment_insured        TINYINT(1)    NOT NULL DEFAULT 0,
    insurance_prefecture      VARCHAR(10)   NOT NULL DEFAULT '' COMMENT '保険料率（支部）',
    tax_category              VARCHAR(10)   NOT NULL DEFAULT '',
    dependents                INT           NOT NULL DEFAULT 0,
    resident_tax              INT           NOT NULL DEFAULT 0,
    paid_leave_hours_per_day  DECIMAL(5,2)  NOT NULL DEFAULT 8,
    PRIMARY KEY (batch_id, employee_no),
    CONSTRAINT fk_staff_batch FOREIGN KEY (batch_id) REFERENCES import_batches (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='スタッフ情報（取込ごと）';

-- 給与計算書・賃金台帳（BatchData.Payroll。CSVの全項目は values に JSON で保持。年に数万行）
CREATE TABLE import_payroll (
    batch_id     VARCHAR(40)   NOT NULL,
    line_no      INT           NOT NULL,
    employee_no  VARCHAR(10)   NOT NULL,
    name         VARCHAR(100)  NOT NULL DEFAULT '',
    pay_date     DATE          NOT NULL,
    `values`     JSON          NOT NULL COMMENT '項目名 → 値（CSVのまま）',
    PRIMARY KEY (batch_id, line_no),
    KEY ix_payroll_staff (employee_no, pay_date),
    KEY ix_payroll_pay_date (pay_date),
    CONSTRAINT fk_payroll_batch FOREIGN KEY (batch_id) REFERENCES import_batches (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='給与計算書・賃金台帳（原本）';

-- 入力結果一覧（BatchData.Conditions。受注引当ごとの単価・時間の端数処理）
CREATE TABLE import_conditions (
    batch_id             VARCHAR(40)    NOT NULL,
    line_no              INT            NOT NULL,
    close_date           DATE           NOT NULL,
    employee_no          VARCHAR(10)    NOT NULL,
    staff_name           VARCHAR(100)   NOT NULL DEFAULT '',
    order_no             VARCHAR(10)    NOT NULL,
    order_name           VARCHAR(200)   NOT NULL DEFAULT '',
    basic                DECIMAL(12,4)  NULL,
    overtime             DECIMAL(12,4)  NULL,
    night                DECIMAL(12,4)  NULL,
    night_overtime       DECIMAL(12,4)  NULL,
    holiday              DECIMAL(12,4)  NULL,
    paid_leave_hourly    DECIMAL(12,4)  NULL,
    premium_base         DECIMAL(12,4)  NULL,
    over60               DECIMAL(12,4)  NULL,
    basic_round_unit     INT            NULL,
    basic_round_mode     VARCHAR(10)    NULL COMMENT 'Floor/Round/Ceiling',
    overtime_round_unit  INT            NULL,
    overtime_round_mode  VARCHAR(10)    NULL,
    amount_rounding      VARCHAR(10)    NULL,
    `values`             JSON           NOT NULL COMMENT '項目名 → 値（CSVのまま）',
    PRIMARY KEY (batch_id, line_no),
    KEY ix_conditions_staff (employee_no, order_no, close_date),
    CONSTRAINT fk_conditions_batch FOREIGN KEY (batch_id) REFERENCES import_batches (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='入力結果一覧（原本）';

-- 月別社会保険料一覧（BatchData.Insurance）
CREATE TABLE import_insurance (
    batch_id                  VARCHAR(40)   NOT NULL,
    line_no                   INT           NOT NULL,
    employee_no               VARCHAR(10)   NOT NULL,
    name                      VARCHAR(100)  NOT NULL DEFAULT '',
    tax_category              VARCHAR(10)   NOT NULL DEFAULT '',
    health                    BIGINT        NOT NULL DEFAULT 0,
    care                      BIGINT        NOT NULL DEFAULT 0,
    pension                   BIGINT        NOT NULL DEFAULT 0,
    pension_fund              BIGINT        NOT NULL DEFAULT 0,
    employment                BIGINT        NOT NULL DEFAULT 0,
    total                     BIGINT        NOT NULL DEFAULT 0,
    employer_health           BIGINT        NOT NULL DEFAULT 0,
    employer_care             BIGINT        NOT NULL DEFAULT 0,
    employer_pension          BIGINT        NOT NULL DEFAULT 0,
    employer_pension_fund     BIGINT        NOT NULL DEFAULT 0,
    employer_child_allowance  BIGINT        NOT NULL DEFAULT 0,
    employer_employment       BIGINT        NOT NULL DEFAULT 0,
    employer_accident         BIGINT        NOT NULL DEFAULT 0,
    employer_total            BIGINT        NOT NULL DEFAULT 0,
    PRIMARY KEY (batch_id, line_no),
    KEY ix_insurance_staff (employee_no),
    CONSTRAINT fk_insurance_batch FOREIGN KEY (batch_id) REFERENCES import_batches (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='月別社会保険料一覧（原本）';

-- 取込確認待ち（pending/{token}.json。取込確定まで一時的に保持し、確定・取消で削除する）
-- 中身（BatchData）は大きい（賃金台帳1年分で数十MB）ため、gzip で圧縮して保存する
CREATE TABLE pending_imports (
    token        CHAR(32)      NOT NULL,
    kind         VARCHAR(20)   NULL,
    file_name    VARCHAR(255)  NOT NULL,
    uploaded_by  VARCHAR(50)   NOT NULL,
    uploaded_at  DATETIME(3)   NOT NULL,
    body_gzip    LONGBLOB      NOT NULL COMMENT 'PendingImport の JSON を gzip 圧縮したもの',
    PRIMARY KEY (token),
    KEY ix_pending_uploaded_at (uploaded_at)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='取込確認待ち（一時）';

-- =====================================================================
-- 補正・修正（本システムで入力するデータ）
-- =====================================================================

-- 勤務の補正（corrections.json。取消しても行は消さず、取消の記録を残す）
CREATE TABLE corrections (
    id              VARCHAR(40)   NOT NULL,
    batch_id        VARCHAR(40)   NOT NULL,
    month           CHAR(7)       NOT NULL,
    employee_no     VARCHAR(10)   NOT NULL,
    staff_name      VARCHAR(100)  NOT NULL DEFAULT '',
    order_no        VARCHAR(10)   NOT NULL,
    order_name      VARCHAR(200)  NOT NULL DEFAULT '',
    work_date       DATE          NOT NULL,
    before_kind     VARCHAR(20)   NULL,
    before_start    INT           NULL,
    before_end      INT           NULL,
    before_break    INT           NULL,
    after_kind      VARCHAR(20)   NOT NULL,
    after_start     INT           NULL,
    after_end       INT           NULL,
    after_break     INT           NOT NULL DEFAULT 0,
    reason          TEXT          NOT NULL,
    evidence        TEXT          NULL,
    corrected_by    VARCHAR(50)   NOT NULL,
    corrected_at    DATETIME(3)   NOT NULL,
    revoked         TINYINT(1)    NOT NULL DEFAULT 0,
    revoked_by      VARCHAR(50)   NULL,
    revoked_at      DATETIME(3)   NULL,
    revoke_reason   TEXT          NULL,
    PRIMARY KEY (id),
    KEY ix_corrections_month (month, employee_no),
    KEY ix_corrections_batch (batch_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='勤務の補正';

-- 賃金の修正（wage-adjustments.json）
CREATE TABLE wage_adjustments (
    id           VARCHAR(40)   NOT NULL,
    month        CHAR(7)       NOT NULL,
    employee_no  VARCHAR(10)   NOT NULL,
    staff_name   VARCHAR(100)  NOT NULL DEFAULT '',
    item         VARCHAR(20)   NOT NULL COMMENT 'WageItem',
    calculated   BIGINT        NOT NULL,
    before_amount BIGINT       NOT NULL,
    after_amount BIGINT        NOT NULL,
    reason       TEXT          NOT NULL,
    evidence     TEXT          NULL,
    adjusted_by  VARCHAR(50)   NOT NULL,
    adjusted_at  DATETIME(3)   NOT NULL,
    revoked      TINYINT(1)    NOT NULL DEFAULT 0,
    revoked_by   VARCHAR(50)   NULL,
    revoked_at   DATETIME(3)   NULL,
    PRIMARY KEY (id),
    KEY ix_wage_adjustments_month (month, employee_no)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='賃金の修正';

-- 速払申請（advances.json）
CREATE TABLE advance_requests (
    id                    VARCHAR(40)   NOT NULL,
    employee_no           VARCHAR(10)   NOT NULL,
    staff_name            VARCHAR(100)  NOT NULL DEFAULT '',
    workplace             VARCHAR(200)  NOT NULL DEFAULT '',
    work_month            CHAR(7)       NOT NULL,
    amount                BIGINT        NOT NULL,
    fee                   BIGINT        NOT NULL,
    transfer_amount       BIGINT        NOT NULL,
    available_at_request  BIGINT        NOT NULL,
    requested_at          DATETIME(3)   NOT NULL,
    scheduled_date        DATE          NOT NULL,
    status                VARCHAR(20)   NOT NULL COMMENT 'Requested/Approved/Transferred/Rejected',
    auto_approved         TINYINT(1)    NOT NULL DEFAULT 0,
    approved_by           VARCHAR(50)   NULL,
    approved_at           DATETIME(3)   NULL,
    transferred_at        DATETIME(3)   NULL,
    reject_reason         TEXT          NULL,
    channel               VARCHAR(50)   NOT NULL DEFAULT '',
    updated_at            DATETIME(3)   NOT NULL,
    PRIMARY KEY (id),
    KEY ix_advances_staff (employee_no, work_month),
    KEY ix_advances_status (status, scheduled_date)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='速払申請';

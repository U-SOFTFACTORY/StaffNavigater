-- =====================================================================
-- staffnav（労務資料支援）テーブル定義  003：スタッフの住所・電話番号（賃金台帳のヘッダーに印字）
--
-- 実行：管理用ユーザー（staffnavi_admin）で staffnavi DB に対して実行する（アプリのデプロイ前に1回だけ）
--   "C:\Program Files\MariaDB 11.4\bin\mariadb.exe" -u staffnavi_admin -p -h 127.0.0.1 -P 3307 staffnavi < 003_staff_address.sql
--
-- 内容
--   ・import_staff に郵便番号・住所・電話番号を追加する
--   ・すでに取り込んだスタッフは空欄のまま。デプロイ後にスタッフ全データCSVを取り込み直すと入る
-- =====================================================================

USE staffnavi;
SET NAMES utf8mb4;

ALTER TABLE import_staff
    ADD COLUMN IF NOT EXISTS postal_code VARCHAR(20)  NOT NULL DEFAULT '' COMMENT '郵便番号' AFTER paid_leave_hours_per_day,
    ADD COLUMN IF NOT EXISTS address     VARCHAR(500) NOT NULL DEFAULT '' COMMENT '住所（住所1〜3）' AFTER postal_code,
    ADD COLUMN IF NOT EXISTS phone       VARCHAR(50)  NOT NULL DEFAULT '' COMMENT '電話番号' AFTER address;

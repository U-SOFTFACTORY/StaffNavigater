-- =====================================================================
-- staffnav（労務資料支援）テーブル定義  002：ログインIDのメールアドレス化・MFA（認証アプリ）
--
-- 実行：管理用ユーザー（staffnavi_admin）で staffnavi DB に対して実行する（アプリのデプロイ前に1回だけ）
--   "C:\Program Files\MariaDB 11.4\bin\mariadb.exe" -u staffnavi_admin -p -h 127.0.0.1 -P 3307 staffnavi < 002_user_email_mfa.sql
--
-- 内容
--   ・app_users.login_id をメールアドレスが入る長さ（254文字）にする
--   ・app_users に「次のログインでパスワード変更が必要」（初期パスワード・再発行のとき 1）を追加する
--   ・user_mfa（認証アプリの秘密鍵）を追加する。管理者（設定ファイルのユーザー）の分もここに入れる
-- =====================================================================

USE staffnavi;
SET NAMES utf8mb4;

ALTER TABLE app_users
    MODIFY login_id VARCHAR(254) NOT NULL,
    ADD COLUMN IF NOT EXISTS must_change_password TINYINT(1) NOT NULL DEFAULT 0 AFTER password_hash;

CREATE TABLE IF NOT EXISTS user_mfa (
    login_id    VARCHAR(254)  NOT NULL,
    secret      VARCHAR(64)   NOT NULL COMMENT '認証アプリの秘密鍵（Base32）',
    enabled_at  DATETIME(3)   NOT NULL COMMENT '登録した日時',
    last_step   BIGINT        NOT NULL DEFAULT 0 COMMENT '最後に使った確認コードの時刻（30秒単位。同じコードの使い回しを防ぐ）',
    PRIMARY KEY (login_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci COMMENT='MFA（認証アプリ）の登録';

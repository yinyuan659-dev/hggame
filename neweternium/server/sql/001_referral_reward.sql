-- ============================================================
-- 一代推广充值奖励 - 数据库迁移
-- 执行方式: docker exec -i eternium-pg psql -U eternium eternium < 001_referral_reward.sql
-- ============================================================

BEGIN;

-- 1. 推广奖励的主播配置表（独立于 SQLite 中的 anchors 表）
-- anchors 表在 SQLite 中，主键是 code TEXT（如 "T001"）
-- 这里用 anchor_code 关联，避免跨数据库查询
CREATE TABLE IF NOT EXISTS referral_anchor_config (
    anchor_code VARCHAR(10) PRIMARY KEY,
    -- 推广充值奖励比例，0=不启用，0.20=20%返现给邀请人
    referral_reward_rate NUMERIC(5, 4) NOT NULL DEFAULT 0,
    -- 主播名称（冗余存储，方便查询展示）
    anchor_name VARCHAR(100),
    -- 时间戳
    created_at TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW()
);

COMMENT ON TABLE referral_anchor_config
    IS '推广奖励主播配置，anchor_code 对应 SQLite anchors.code';

-- 2. 推广奖励流水表
CREATE TABLE IF NOT EXISTS referral_rewards (
    id              BIGSERIAL PRIMARY KEY,
    -- 邀请人（获得奖励的玩家 uuid，如 "MMID-xxx"）
    referrer_uuid   VARCHAR(128) NOT NULL,
    -- 被邀请人（充值的玩家 uuid）
    referee_uuid    VARCHAR(128) NOT NULL,
    -- 关联的充值订单号
    order_id        VARCHAR(128) NOT NULL,
    -- 被邀请人充值金额
    recharge_amount NUMERIC(12, 2) NOT NULL,
    -- 奖励比例（快照，防止后续修改影响历史记录）
    reward_rate     NUMERIC(5, 4) NOT NULL,
    -- 奖励金额
    reward_amount   NUMERIC(12, 2) NOT NULL,
    -- 所属主播 code（如 "T001"）
    anchor_code     VARCHAR(10) NOT NULL,
    -- 状态: pending=待发放, completed=已发放, refunded=已退款撤销
    status          VARCHAR(20) NOT NULL DEFAULT 'pending',
    -- 时间戳
    created_at      TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW(),
    updated_at      TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW()
);

-- 避免同一订单重复发放
CREATE UNIQUE INDEX IF NOT EXISTS idx_referral_rewards_order_id
    ON referral_rewards (order_id);

CREATE INDEX IF NOT EXISTS idx_referral_rewards_referrer
    ON referral_rewards (referrer_uuid, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_referral_rewards_referee
    ON referral_rewards (referee_uuid, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_referral_rewards_anchor
    ON referral_rewards (anchor_code, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_referral_rewards_status
    ON referral_rewards (status) WHERE status = 'pending';

-- 3. 推广奖励余额表（每个玩家一条记录，用 uuid 标识）
CREATE TABLE IF NOT EXISTS referral_balances (
    id              BIGSERIAL PRIMARY KEY,
    player_uuid     VARCHAR(128) NOT NULL UNIQUE,
    -- 当前可用余额（游戏内钻石或等价物）
    balance         NUMERIC(12, 2) NOT NULL DEFAULT 0,
    -- 累计获得总额
    total_earned    NUMERIC(12, 2) NOT NULL DEFAULT 0,
    -- 累计已提取/使用
    total_withdrawn NUMERIC(12, 2) NOT NULL DEFAULT 0,
    -- 邀请的总人数（首次充值才算）
    referee_count   INTEGER NOT NULL DEFAULT 0,
    -- 时间戳
    created_at      TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW(),
    updated_at      TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW()
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_referral_balances_player
    ON referral_balances (player_uuid);

-- 4. 推广奖励邮件队列表（游戏内邮件通知）
CREATE TABLE IF NOT EXISTS referral_mail_queue (
    id              BIGSERIAL PRIMARY KEY,
    -- 收件人玩家 uuid
    player_uuid     VARCHAR(128) NOT NULL,
    -- 邮件标题
    mail_title      VARCHAR(200) NOT NULL,
    -- 邮件正文
    mail_body       TEXT NOT NULL,
    -- 附带的钻石奖励数量（0=纯通知邮件）
    gem_amount      INTEGER NOT NULL DEFAULT 0,
    -- 关联的 referral_reward ID
    reward_id       BIGINT,
    -- 状态: pending=待发送, sent=已发送, failed=发送失败
    status          VARCHAR(20) NOT NULL DEFAULT 'pending',
    -- 重试次数
    retry_count     INTEGER NOT NULL DEFAULT 0,
    -- 错误信息
    error_message   TEXT,
    -- 时间戳
    created_at      TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW(),
    sent_at         TIMESTAMP WITH TIME ZONE
);

CREATE INDEX IF NOT EXISTS idx_referral_mail_queue_pending
    ON referral_mail_queue (status, created_at)
    WHERE status = 'pending';

CREATE INDEX IF NOT EXISTS idx_referral_mail_queue_player
    ON referral_mail_queue (player_uuid, created_at DESC);

-- 5. 确保 player_mails 表存在（游戏内邮件系统）
-- player_mails 也用 uuid 标识玩家
CREATE TABLE IF NOT EXISTS player_mails (
    id          BIGSERIAL PRIMARY KEY,
    player_uuid VARCHAR(128) NOT NULL,
    sender      VARCHAR(50) NOT NULL DEFAULT 'system',
    title       VARCHAR(200) NOT NULL,
    body        TEXT NOT NULL,
    gem_reward  INTEGER NOT NULL DEFAULT 0,
    is_read     BOOLEAN NOT NULL DEFAULT FALSE,
    -- 来源标识，用于防止重复发放
    source      VARCHAR(50),
    source_id   BIGINT,
    created_at  TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_player_mails_player
    ON player_mails (player_uuid, is_read, created_at DESC);

-- 防止推广邮件重复发放（同一 referral_mail_queue id 只能发一封邮件）
CREATE UNIQUE INDEX IF NOT EXISTS idx_player_mails_referral_unique
    ON player_mails (source, source_id)
    WHERE source = 'referral';

-- 6. H5 推广中心 token 表（独立于 SQLite play_sessions）
CREATE TABLE IF NOT EXISTS referral_h5_tokens (
    token       VARCHAR(128) PRIMARY KEY,
    player_uuid VARCHAR(128) NOT NULL,
    player_name VARCHAR(200),
    anchor_code VARCHAR(10),
    created_at  TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW(),
    expired_at  TIMESTAMP WITH TIME ZONE NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_referral_h5_tokens_expired
    ON referral_h5_tokens (expired_at);

COMMIT;

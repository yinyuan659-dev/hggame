-- ============================================================
-- 一代推广充值奖励 - 数据库迁移
-- 执行方式: docker exec -i eternium-pg psql -U eternium eternium < 001_referral_reward.sql
-- ============================================================

BEGIN;

-- 1. 在 anchors 表添加推广奖励比例字段
-- 默认 0 表示不启用推广奖励，0.20 表示 20% 返现
ALTER TABLE anchors
    ADD COLUMN IF NOT EXISTS referral_reward_rate NUMERIC(5, 4) NOT NULL DEFAULT 0;

COMMENT ON COLUMN anchors.referral_reward_rate
    IS '推广充值奖励比例，0=不启用，0.20=20%返现给邀请人';

-- 2. 推广奖励流水表
CREATE TABLE IF NOT EXISTS referral_rewards (
    id              BIGSERIAL PRIMARY KEY,
    -- 邀请人（获得奖励的玩家）
    referrer_id     BIGINT NOT NULL,
    -- 被邀请人（充值的玩家）
    referee_id      BIGINT NOT NULL,
    -- 关联的充值订单号
    order_id        VARCHAR(128) NOT NULL,
    -- 被邀请人充值金额
    recharge_amount NUMERIC(12, 2) NOT NULL,
    -- 奖励比例（快照，防止后续修改影响历史记录）
    reward_rate     NUMERIC(5, 4) NOT NULL,
    -- 奖励金额
    reward_amount   NUMERIC(12, 2) NOT NULL,
    -- 所属主播 ID
    anchor_id       BIGINT NOT NULL,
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
    ON referral_rewards (referrer_id, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_referral_rewards_referee
    ON referral_rewards (referee_id, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_referral_rewards_anchor
    ON referral_rewards (anchor_id, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_referral_rewards_status
    ON referral_rewards (status) WHERE status = 'pending';

-- 3. 推广奖励余额表（每个玩家一条记录）
CREATE TABLE IF NOT EXISTS referral_balances (
    id              BIGSERIAL PRIMARY KEY,
    player_id       BIGINT NOT NULL UNIQUE,
    -- 当前可用余额（游戏内钻石或等价物）
    balance         NUMERIC(12, 2) NOT NULL DEFAULT 0,
    -- 累计获得总额
    total_earned    NUMERIC(12, 2) NOT NULL DEFAULT 0,
    -- 累计已提取/使用
    total_withdrawn NUMERIC(12, 2) NOT NULL DEFAULT 0,
    -- 邀请的总人数
    referee_count   INTEGER NOT NULL DEFAULT 0,
    -- 时间戳
    created_at      TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW(),
    updated_at      TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW()
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_referral_balances_player
    ON referral_balances (player_id);

-- 4. 推广奖励邮件队列表（游戏内邮件通知）
CREATE TABLE IF NOT EXISTS referral_mail_queue (
    id              BIGSERIAL PRIMARY KEY,
    -- 收件人玩家 ID
    player_id       BIGINT NOT NULL,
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
    ON referral_mail_queue (player_id, created_at DESC);

COMMIT;

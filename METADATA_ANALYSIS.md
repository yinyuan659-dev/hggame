# Star Sailors — IL2CPP Metadata 全量分析报告

- **游戏**: Star Sailors: Turn-Based RPG（Com2uS Holdings / GAMEVIL, Hive 平台）
- **版本**: 1.4.08 (versionCode 233) / Unity 2022.3.62f3 / IL2CPP metadata **v31**
- **数据源**: `E:\gameqifei\dumped\global-metadata-decrypted.dat`（运行时内存 dump，**已解密**，magic `0xFAB11BAF` 有效）
  - 19.26 MB / 114 程序集 / 22,433 类型 / 160,295 方法 / 109,629 字段 / 24,036 字符串常量
- **分析方法**:
  1. `craft-anything-cli --deep game-unity-code-names-show` 分页导出 types / methods / strings（每页 5000）。
  2. 自研 C# 解析器（PowerShell `Add-Type`）直读 IL2CPP v31 的 `Il2CppFieldDefinition`(12B) / `Il2CppTypeDefinition`(88B) 表，**精确恢复每个类型的全部字段名**（CLI 本身只给字段数不给字段名）。
  3. 用 `get_` 属性访问器交叉校验字段恢复结果。
- **产物目录**: `E:\gameqifei\dumped\meta_export\`（`types.jsonl` / `methods.jsonl` / `strings.jsonl` / `fields_by_index.tsv` / `master.tsv` / 各 `cat_*.txt`）

> **对此前报告的重大修正**：此前 `REVERSE_ANALYSIS.md` 认为 metadata「加密+截断，无法导出类型」。本次基于**运行时解密 dump**，已完整导出全部类/字段/方法/枚举/字符串。此前「协议=纯 JSON」「协议=纯 Protobuf」两种说法均**部分正确**：真实架构是 **Protobuf 信封 + JSON 负载**（见 §1）。

---

## 0. 执行摘要（最重要结论）

| 维度 | 结论 |
|---|---|
| 主游戏服传输 | **HTTPS `POST /{Controller}/{Action}`**，端口在正式服为 443，测试服见 `:5140/:5141` |
| Wire 封装 | Protobuf `CommonDef.JsonPacket { int32 PacketID; bytes BytesData }`，`BytesData` 为 Newtonsoft JSON 序列化的 `Packet.Req*/Res*` 对象 |
| 引导接口 | `POST /Character/ServerInfo`（返回 Protobuf `CommonDef.ServerInfo`，给出 Game/Chat 服 IP/Port/channel） |
| 聊天/公会服 | **独立 TCP Socket + AES256**，二进制长度前缀包，`Chat2C`(服→端) / `C2Chat`(端→服) 全为 Protobuf 消息 |
| 业务 Controller | **35 个真实控制器 / ~220 个 Action**（§2），与 348 个 `*Req` / 322 个 `*Res` 一一对应 |
| 玩家存档模型 | `SharedDataDef` 共 148 个结构（Character/Equipment/MemoryPiece/Artifact/Pet/Item/Stage/Gacha/Shop/Guild...）(§3) |
| 服务器数值表 | `Sailor.Table.Client` 247 张表（列定义已完整恢复）+ `Sailor.Table.Shared` 为全局枚举字典 (§4) |
| 数值体系 | 6 元素(FIRE/WIND/EARTH/WATER/LIGHT/DARK)、30 项角色属性、150 种战斗效果、4 职业、TGameConst 77 常量、TBattleConst 24 常量 (§5) |
| 错误码 | `Shared.Packet.ErrorCode`：**248 个**错误码枚举，可直接用于服务端返回 (§6) |
| 数值表 CDN | `https://sailor-fn.qpyou.cn/sailor/tabledata/{track}_{ver}/{platform}/version.json`（无鉴权静态文件） |

---

## 1. 网络架构与协议层

### 1.1 双服务器 + 双传输

```
[客户端 IL2CPP]
   │  (1) HTTPS 引导
   ├──────────────► POST https://sailor-live-game.qpyou.cn/Character/ServerInfo
   │                返回 Protobuf CommonDef.ServerInfo（Game/Chat 服 ip:port, channel, 维护状态…）
   │
   │  (2) 主游戏 RPC（全部业务）—— HTTPS，长连接复用
   ├──────────────► POST https://{GameServerIp}:{Port}/{Controller}/{Action}
   │                Body = Protobuf JsonPacket{ PacketID, BytesData=JSON(Packet.Req*) }
   │                Resp = Protobuf JsonPacket{ PacketID, BytesData=JSON(Packet.Res*) }
   │
   └─ (3) 聊天 / 公会 —— TCP Socket + AES256（二进制）
                     ChattingServerIp:ChattingServerPort
                     C2Chat.* (端→服) / Chat2C.* (服→端)  全为 Protobuf
```

关键类型证据：
- `Sailor.SystemNetwork`（36 字段 / 300 方法）—— 主游戏服 HTTP 客户端。字段含 `keepAliveTime, sessionTimeoutSecond, LONG_WAIT_URL, packetList, LastPacket, LBTargetServer`。方法含 `Send / WaitSend / ProcessServerInfo / StartKeepAlive / CheckSession / Relogin`。
- `RemoteClient.*` —— 聊天/公会 TCP 客户端：`TcpSocket{Socket,ServerIP,Port,AesPtr}`、`NetDef{MAX_BUF_SIZE,ID_SIZE,PACKET_LEN,ENCRYPTION,HeaderSize}`、`RecvPacket{PacketID,RecvMsg}`、`PacketHandler{RecvMsgQueue}`、`Aes256{AesPtr}`、`ChattingClient`、`GuildClient`。
- `TcpServer.*` —— `AsyncTcpServer{Address,Port,...}`、`SimpleProtocolFilter{HEADER_SIZE,msgs}`（长度前缀分包）。
- `PacketEnum.ServerType = { None, Game, Chatting, Guild }`。

### 1.2 Wire 信封（Protobuf）

`CommonDef`（Google.Protobuf 生成）:

```protobuf
message JsonPacket {        // 主游戏服每个 HTTP body 的外层信封
  int32 PacketID   = 1;     // 标识 Req/Res 类型
  bytes BytesData  = 2;     // = UTF8( Newtonsoft JSON ( Packet.Req*/Res* ) )
}
message ServerInfo {        // /Character/ServerInfo 的响应
  ServerType ServerType; int64 ServerUID; string Ip; int32 Port;
  int64 GameServerUID; int64 ChatServerUID; int32 CurUserCnt; int32 MaxUserCnt;
  int32 ChatServerChannel; bool IsBlock; int64 NextUpdateTimeTicks;
  bool IsOutOfService; int32 ActionType; int32 ForceAction;
}
message UserInfo { int64 SUID; int64 AccountUID; int64 UserUID; string Name;
                   ServerType ServerType; int64 ServerUID; int64 GuildUID; int64 LoginTicks; string DID; }
message LoginInfo { int64 AccountUID; int64 SUID; string Name; int64 ServerUID; int64 LoginTicks; string DID; int64 LogineTime; }
```

> 若只做抓包观测，HTTP body 会是 protobuf 二进制（外层 JsonPacket），其中第 2 字段再解出一段 JSON —— 这解释了之前既像 protobuf 又像 JSON 的矛盾。

### 1.3 连接/会话相关响应

```csharp
// 引导/切服/负载均衡
ConnectServerInfoRes { string GameServerIp; int GameServerPort; string ChattingServerIp; int ChattingServerPort; LoadBalancerTargetServer LoadBalancerTargetServer; }
AppSwitchingRes      { string Domain; int Port; ServerType ServerType; bool IsService; }
LoadBalancerTargetServer { string GameServerIp; int GameServerPort; string ChattingServerIp; int ChattingServerPort; }
LivePatchRes         { int ActionType; bool ForceAction; LoadBalancerTargetServer LoadBalancerTargetServer; string Message; }
MaintenanceMessage   { string KoKR; EnUS; JaJP; ZhCN; ZhTW; IdID; ViVN; ThTH; }   // 8 语维护文案
PacketRes            { int ErrorCode; LivePatchRes LivePatch; }   // 所有 Res 的公共基类字段
KeepAliveReq { long UserUID; bool IsUsedGameGuard; byte[] GameGuardGmi }  → KeepAliveRes { long CurrentTicks }
```

---

## 2. 完整 Controller / Action 接口清单

路由形如 `POST /{Controller}/{Action}`。下表为从字符串常量中提取、并与 `Packet.Req/Res` 配对后的**真实业务接口**（已剔除 shader/MIME/音效等噪声；完整原始路由见 `meta_export/routes.txt`）。命名规律：`Controller/Action` ↔ `{Action}Req` / `{Action}Res`（个别有前缀差异，已在 §3 列出字段）。

### 2.1 账号 / 角色生命周期 — `Character`
| Action | Req → Res | 关键字段 |
|---|---|---|
| `Character/Login` | `LoginAccountReq`→`LoginAccountRes` | Token, Verify, IsUsedAppGurad, Platform → AccountData(`AccountInfo`) |
| `Character/CreateChar` | `CreateUserReq`→(含于 Load) | SUID, Name, TID, Lang, Sound, Country |
| `Character/LoadChar` | `LoadUserDataReq`→`LoadUserDataRes` | **64 字段全量存档**（见 §3.1） |
| `Character/LoadStage` | `LoadUserStageDataReq`→`LoadUserStageDataRes` | 18 张 StageMap |
| `Character/LoadCharFinish` | `LoadUserFinishDataReq`→`LoadUserFinishDataRes` | ItemMap/PetMap/FirstGet* |
| `Character/Logout` | `LogoutAccountReq`→`LogoutAccountRes` | SUID |
| `Character/DeleteAccount` | `DeleteAccountReq`→`DeleteAccountRes` | PlayerToken, AccessToken |
| `Character/AppGuardValify` | `CheckAppGuardReq`→`CheckAppGuardRes` | AppGuardStatus（Hercules 反作弊校验） |
| `Character/NetworkTimeOut` | `NetworkTimeOutReq` | BuildType, Msg |
| `Character/OtherCharacterInfo` | `OtherCharacterInfoReq`→`OtherCharacterInfoRes` | OtherSUID, CharacterUIDList |
| `Character/FavoriteChange` | `CharacterFavoriteChangeReq`→Res | CharUID, Favorite |
| `Character/PieceUse` | `CharacterPieceUseReq`→Res | TID |
| `Character/AchievementClearGet` | `CharacterAchievementClearGetReq`→Res | TID |
| `Common/KeepAlive` | `KeepAliveReq`→`KeepAliveRes` | 心跳 |
| `Version/Check` | `VersionReq`→`VersionRes` | AppVersionName, TableVersionCode, Platform |

### 2.2 养成 — `CharacterGrowth` / `PetGrowth` / `MemoryPieceGrowth` / `TeamEnhance` / `Compose` / `ItemCraft`
| Action | Req |
|---|---|
| `CharacterGrowth/QualityUp` | `CharacterQualityUpReq`(CharUID) |
| `CharacterGrowth/SkillUp` | `CharacterSkillUpReq`(CharUID,BaseSkillTID,SkillTID,SubSkillRequireAmount) |
| `CharacterGrowth/LevelReset` | `CharacterLevelResetReq`(CharUID) |
| `PetGrowth/SkillUp` | `PetSkillUpReq`(PetUID,BaseSkillTID,SkillTID,MaterialItems,MaterialPetUIDList) |
| `PetGrowth/Uncap` | `PetUncapReq`(PetUID,MaterialPetUIDList) |
| `MemoryPieceGrowth/SkillUp` | `MemoryPieceSkillUpReq`(MemoryPieceUID,BaseSkillTID,SkillTID,Materials) |
| `MemoryPieceGrowth/Uncap` | `MemoryPieceUncapReq`(MemoryPieceUID,MaterialMemoryPieceUIDList,MaterialItemUIDList) |
| `TeamEnhance/Open` · `Activate` · `LevelUp` · `SlotChange` | `TeamEnhance*Req` |
| `Compose/Pet` | `ComposePetReq`(ComposePetList[MaterialPetUIDList,ProbUpItemAmount]) |
| `Compose/ReArtifact` | `ComposeReArtifactReq`(ComposeArtifactList) |
| `ItemCraft/Compose` · `Dismantle` | `ItemCraftComposeReq/ItemCraftDismantleReq`(ItemCraftTID,Amount) |

### 2.3 道具 / 装备 — `Item` / `Dismantle`
`Item/Equip`(`ItemEquipReq`: CharUID,MemoryPieceUID,ArmorHead/Chest/Pants/Ring/AmuletUID,ArtifactUID,ArtifactSlot) ·
`Item/UnEquip` · `Item/EquipCostume`(TID,CharUID) · `Item/LockItem`(UID,TID,IsLock) · `Item/DestroyItem` ·
`Item/ExpItemUse`(`ItemUseExpReq`) · `Item/ChargeItemUse`(`ItemUseChargeReq`) · `Item/CharacterSelectUse` ·
`Item/DecStamina` · `Item/EquipmentEnchant`(EquipmentUID,ChangeType,FixSlotList) · `Item/EquipmentEnchantApply` ·
`Item/EquipmentEnchantSlotFix` · `Item/GetEquipFilterList` · `Item/EquipFilterSave`/`EquipFilterDelete` ·
`Dismantle/Item`(ItemType,DismantleEquipmentUIDList,DismantleArtifactUIDList) · `Dismantle/MemoryPiece`(MemoryPieceUIDList,RequestKey) · `Dismantle/MemoryPieceResult`

### 2.4 关卡 / 战斗 — `Stage` / `StoryStage`
回合制战斗流程（关键）：`Stage/EnterStage` → `Stage/StartWave` → `Stage/PreStartTurn` → `Stage/StartTurn`(多回合) → `Stage/EndWave` → `Stage/LeaveStage`。

| Action | Req | 说明 |
|---|---|---|
| `Stage/EnterStage` | `EnterStageReq`(StageTID,TeamNo,TeamNo2,FixEntries,IsAchievementMode,FreeCostCount,IsDistortionMode,GameGuardGmi) | 进入关卡，返回 `EnterStageRes`(21字段，含 SpawnNpcMap/SpawnCharList/OverDriveData/无尽卡牌) |
| `Stage/StartWave` | `StartWaveReq`(WaveStep,InfiniteCardID) | → `StartWaveRes`(NpcActionList,BufList,BossNextSkillTID…) |
| `Stage/StartTurn` | `StartTurnReq`(IsUsedOverDrive,AttackList[`Attack`]) | → `StartTurnRes`(SeqDamageList,CoolTimeList,OverDriveData,GameOverType…) |
| `Stage/PreStartTurn` | `PreStartTurnReq`(QteCount,ReplaceMap) | QTE/替补 |
| `Stage/EndWave` | `EndWaveReq`(WaveStep,BattleOption) | → `EndWaveRes`(22字段,结算奖励/下一关) |
| `Stage/LeaveStage` | `LeaveStageReq`(StageTID,Reason,IsRetry) | |
| `Stage/AutoClear` | `AutoClearReq`(TID,SubTID,StageTID,AutoClearPlayCount) | 扫荡 |
| `Stage/ChargeEnterCount` | `ChargeEnterCountReq`(StageTID) | |
| `Stage/FirstJoin` | `StageFirstJoinReq`(StageTID) | |
| `Stage/GetBattleLog` | `GetStageBattleLogReq`(StageTID)→`PcBattleLog` | |
| `Stage/GiveUpStageInLobby` | `GiveUpStageReq`(StageTID) | |
| 无尽模式 | `Stage/InfiniteWaveInfo`,`InfiniteCardPick`,`InfiniteCardReroll`,`InfiniteCardReset`,`InfiniteReplace` | Infinite Wave |
| 降临/公会 | `Stage/AdventRanking`,`AdventRankCharacterInfo`,`CheckEnterGuildStage`,`ShadowAllBreakRewardRecv` | |
| 剧情关 | `StoryStage/MainStoryClear`,`MainStoryDialogueClear`,`SubStory*`,`CharacterStory*`,`StoryEvent*` | |

### 2.5 抽卡 / 商店 — `Gacha` / `Shop`
`Gacha/Use`(`GachaUseReq`: GachaTID,GachaCount,IsDiscount,ItemUID,UseItemAmount,FreeDiamondAmount,CashDiamondAmount) →
`GachaUseRes`(ConsumeBundle,RewardBundle,Gacha,RewardDetailMap[`GachaRewardDetail`]) ·
`Gacha/PointUse`(`GachaPointUseReq`) · `Gacha/PointMileageChange` · `Gacha/GachaRate`(GachaID)→`GachaRateRes`(OnceGachaRateList,TenthGachaRateList)。

`Shop/ProductPurchase`(ProductPurchaseList[ProductID,BuyCount]) · `Shop/ProductCashPurchase`(含 PurchaseReceipt,IapPayload,MarketID) ·
`Shop/ProductPurchaseByPrizm` · `Shop/ProductCashCheckPurchaseable` · `Shop/SmartPkgApply` · `Shop/MemberShipDailyRewardRecv` · `Shop/ADRewardRecv`。

### 2.6 社交 — `Friend` / `Guild` / `Chat` / `Profile` / `Mailbox`
- `Friend/*`(12): Recommend, Search(SUID), RequestSend, RecvRequest, RecvRequestAccept/Reject, PointSend/PointRecv/PointAllSendAndRecv, Delete, CharacterInfo, GetClearTeamList。
- `Guild/*`(27): Create, Delete, Search, Recommend, Info, ImmediateJoin, JoinRequestSend/Cancel/List/Accept/Reject, MemberLeave/Delete, MemberRole(Master/SubMaster/Demotion), NameChange, IntroduceChange, LangChange, JoinConditionChange, ActivityPolicyChange, Ranking, GuildInfoBeforeBattle, GuildMemBattleDetail/Report, ConfirmGuildBattleReward。
- `Chat/*`(7): GuildChatList, GetChatBotList, GetChatBotMsg(CharTID), SendChatBotMsg(CharTID,Message), GuildChatEmoticonFavorite(List/Save/Delete)。
- `Profile/*`(17): ProfileGet, OtherProfileGet, NicknameChange, IntroduceChange, BirthdayChange, HeroChange, IconChange, TitleChange, DecorationChange, TeamChange, CustomGet/CustomSave, FavoritesCustomSave, AdventRanking, OtherAdventRanking, OtherProfileStamp, OtherCustomGet。
- `Mailbox/*`(4): List(Lang), Read(MailUID), Recv(MailUIDList), Delete(MailUIDList)。

### 2.7 其他业务
- `Achievement/*`(6): RewardRecv, ImmediateClear, DailyMissionPointRewardRecv, EventMissionPointRewardRecv, BattlePassMissionPointRewardRecv, BattlePassForceLvUP。
- `Dispatch/*`(4): CharacterRegister, CharacterCancel, RewardRecv, BonusRewardRecv · `RuinsDispatch/Start`,`RewardRecv`。
- `Relationship/*`(5): CharacterRank, CharacterTopRank, OtherCharacterRank, CharacterRewardRecv, Dialogue。
- `MiniGame/*`(4): Info, Start(GameType), End(PlayID,Score,Suika,Defense,LucyRun,Cards), Ranking。4 种小游戏: SUIKA/DEFENSE/LUCYRUN/CARDS。
- `Team/*`(3): Create, Update(IsAutoSetTeam,TeamList), SaveSupport · `Lobby/TeamChange`。
- `Pet/*`(3): LockPet, OtherPetInfo, UnsetTeam。
- `Option/*`(10): AutoBattle, AutoBattleBurst, SpeedX2, SkipMode, SoundChange, LangChange, LockMemoryPieceChange, LongTouchBattleStart, FriendRecommendChange, NewUserBlessingEndPopup。
- `Tutorial/*`(4): Process, StepRewardRecv, TutorialSkip, TutorialTimeCheck · `MagicScroll/Dialogue`,`RewardRecv`。
- `DataSync/*`(8): ContentsInfoRefresh, ShopInfoRefresh, AdminShopRefresh, EventRefresh, BattlePassRefresh, GetStepBattlePassList, ChatBotMsgRefresh, StageEventTime。
- `RedDot/*`(5): CharacterDelete, ContentsSave, EventPopUpRead, MagicScrollChatDelete, ProfileItemRedDot。
- `Cheat/*`（96 个 `Cheat*Req`，仅内网/QA 用，正式服应屏蔽）。

---

## 3. 数据模型定义（C# 风格）

> 来源：`SharedDataDef`（存档结构）与 `Shared.Packet`（打包/枚举）。字段名为元数据精确恢复；类型为按命名约定推断（`*UID/*TID/*ID/Count/Level/Ticks`=数值，`*List/*Map`=集合，`Is*`=bool，`*Ticks`=.NET DateTime ticks）。

### 3.1 登录全量存档 `LoadUserDataRes`（64 字段，服务端登录核心返回）

```csharp
class LoadUserDataRes {
  int AppGuardStatus;  UserInfo UserData;  UserProfile Profile;
  List<Stamina> StaminaList;  List<Ticket> TicketList;  Lobby Lobby;
  Map<long,Character> CharMap;  List<Team> TeamList;  Map<int,Mastery> MasteryMap;
  // 15 类关卡进度 Map：
  StageAdventureMap, StageMainStoryMap, StageSubStoryMap, StageCharacterStoryMap,
  StageBossBattleMap, StageGrowthMap, StageAdventMap, StageSkillMap, StageTrainingMap,
  StageCharacterBattleMap, StageSummonBattleMap, StageRiftBattleMap, StageStoryEventMap,
  StageCharacterExperienceMap, StageRuinsMap;
  Map ItemMap, EquipmentMap, MemoryPieceMap, ArtifactMap, PetMap, GachaMap, CostumeMap, TutorialMap;
  List ContentList, FirstGetItemList, FirstGetItemSetList, FirstGetCharacterList, FirstGetPetList,
       AchievementPeriodMissionList, AchievementPointRewardList, EventPopUpList, EquipmentFilterList,
       SubEventList, LobbyBannerList, AchievementEventPointRewardList;
  RedDotBundle RedDotBundle;  AchievementBundle AchievementBundle;  DispatchBundle DispatchBundle;
  FriendBundle FriendBundle;  ShopBundle ShopBundle;  ShopSmartPkgBundle ShopSmartPkgBundle;  GuildBundle GuildBundle;
  Option UserOption;  RelationshipCharacterRank; byte[] EncryptData;
  long CurrentTicks, NextDailyResetTicks, NextWeeklyResetTicks, NextMonthlyResetTicks,
       NextShopDailyResetTicks, NextShopWeeklyResetTicks, NextShopMonthlyResetTicks;
}
```

### 3.2 玩家资产实体（`SharedDataDef`）

```csharp
class Character {                 // 角色实例
  long CharacterUID; int TID, Level; long Exp; int QualityValue; long RelationshipExp;
  int RelationshipRewardFlags, RelationshipDialogueID; bool Favorite; int RedDotFlags;
  List<ActorSkil> SkillList;              // ActorSkil { int SkillTID, Level }
  Map EquipSlotMap;                        // EquipSlotItem { long UID, int TID, int ItemTID }
  List ItemSetGroupList;                   // 套装
  Map EquipArtifactSlotMap;                // EquipSlotArtifact { UID, TID, ItemTID, Slot }
  ESupportType SupportType; int CostumeID;
}
class Equipment {                 // 防具（头/胸/裤/戒/护符）
  long EquipmentUID; int TID, ItemTID, Level; long Exp;
  List StatList; Enchant Enchant; long EquipCharUID; bool IsLock; EEquipmentStatus Status; ESupportType SupportType;
}
class MemoryPiece {              // 记忆碎片（角色专属强化件）
  long MemoryPieceUID; int TID, ItemTID, Level; long Exp; int UncapValue;
  long EquipCharUID; bool IsLock; List SkillList; EMemoryPieceStatus Status; ESupportType SupportType;
}
class Artifact {                 // 神器（Artifact1/2/3 槽）
  long ArtifactUID; int TID, ItemTID, Slot, Level; long EquipCharUID; bool IsLock;
  List SkillList; EArtifactStatus Status; ESupportType SupportType;
}
class Pet {                      // 召唤兽/宠物
  long PetUID; int PetTID, UncapValue; List SkillList; bool IsLock; EPetStatus Status; ESupportType SupportType;
}
class Item { long ItemUID; int TID, Amount; long EndTicks; bool IsLock; int RedDotFlag; EItemStatus Status; }
class Stamina { int ItemTID, CurStamina, MaxStamina; long StaminaMaxTicks; int StaminaCharge;
  long NextStaminaChargeResetTicks, RegenTimeTicks, BenefitRegenTimeTicks; List RegenBenefitList; }
class Ticket { int ItemTID, CurTicket, MaxTicket; ETicketChargeType ChargeType; long NextChargeTicks; }
class Mastery { int TID, Level; long Exp; }                    // 元素精通（COMMON/FIRE/.../DARK）
class Costume { int TID; long EquipCharUID; }
class Gacha { long GachaUID; int TID; long StartTicks, EndTicks, NextDiscountResetTicks;
  int Discount, Point, PityCharacterCount, PityMemoryPieceCount, Count; }
```

### 3.3 队伍 / 关卡进度 / 用户资料

```csharp
class Team { int ContentID, TeamNo; bool IsSelected;         // 队伍槽：5角色+1宠
  int CharType1,CharUID1, CharType2,CharUID2, CharType3,CharUID3, CharType4,CharUID4, CharType5,CharUID5, PetType,PetUID; }
class StageBase { int TID, ClearRank, PlayCnt, ClearCnt, NextPlayTurn, RewardFlags, Season, BestTurn; }
class ContentsBase { int TID, SubTID, EventTID, AutoClearCnt; long NextAutoClearResetTicks;
  int EnterCnt, EnterChargeCnt; long NextEnterResetTicks; }
class UserInfo { long UserUID, AccountUID, SUID, UserNameChangeTicks; int BattleSpeed, SelectedTeam;
  List StaminaList; int RelationshipStoryCount, FriendLimitGiftCount;
  long NextFriendLimitGiftCountResetTicks, NextFriendPointStatusResetTicks, NextFriendPointStatusResetTicks;
  int TotalWeeklyRecvFriendPoint; long NextTotalWeeklyRecvFriendPointResetTicks; int RedDotContentsFlags; long TotalPurchasePoint; }
class Option { int Lang, Sound, Country, GameOptionFlags; }     // GameOptionFlags 见 EGameOptionFlags
class AccountInfo { long UID, SUID; bool IsCreate; string EncryptKey, EncryptIv; string AppGuardUCID; }
class Version { int Platform; string AppVersionName; int TableVersionCode; VersionDetail DetailInfo{ MarketUrl, CdnUrl }; }
```

### 3.4 奖励 / 消耗公共包（几乎所有 Res 复用）

```csharp
class RewardBundle {   // 发奖统一结构
  List Items, Characters, Pets; UserInfo UserData; UserProfile Profile;
  Map ItemMap, EquipmentMap, MemoryPieceMap, ArtifactMap, CharacterMap, PetMap, CostumeMap;
  List MasteryList, GachaList, FirstGetItems, FirstGetItemSets, FirstGetCharacters, FirstGetPets, ShopMemberShipList; }
class ConsumeBundle { List Items, Pets, GachaPoints; Map ItemMap, EquipmentMap, MemoryPieceMap, ArtifactMap, PetMap; }
class AchievementBundle { List AchievementPeriodMissionList, AchievementContentList, AchievementBattleList, AchievementBattlePassPointList; }
class ShopBundle { List ShopCategoryList, ShopPeriodList, ShopProductList, ShopList, ShopMemberShipList;
  Map ShopProductMap; List RandomProductList, UpdateProductList; }
class FriendBundle { List FriendList, FriendRecommendList, FriendRecvRequestList; Map CharMap,EquipmentMap,MemoryPieceMap,ArtifactMap,PetMap; bool RecvRequestReddot; }
class GuildBundle { Guild Guild; List MemberList; GuildJoinRequest; }
class DispatchBundle { int BonusPoint; List DispatchCharacterList; }
class RewardItem { long ItemUID; int ItemTID, Amount; bool IsMail; }
class Mailbox { long MailUID; int MailTID; string Title, Message; MailParams; string LinkURL;
  List<MailReward> RewardList; EMailSender Sender; long ExpireTime; bool IsRead; long RecvTime, CreateTime; bool IsDelete; }
class UserProfile { /* 42 字段：SUID,AccountUID,UserUID,UserName,FixTID,TID,Level,Exp,Title,Icon,Border,
  Decoration,DecorationBG,Introduce,Birthday,Coworker1..5UID,PetUID,LoginTicks,LogoutTicks,GuildUID,GuildName,
  GuildRank,GuildScore,AdventRank,AdventScore,... */ }
```

### 3.5 战斗数据结构（`SharedDataDef`，回合制结算核心）

```csharp
class Attack { long CharUID, PetUID; int SkillTID, SkillLv; bool IsTargetPC; int TarPos, CastPos; }   // StartTurnReq.AttackList
class SpawnPc { long CharUID, PetUID; int RemainSp; List<UsedSkillSpInfo> SkillSpInfos; Map SkillUsedCountMap; }
class SpawnNpc { int TID, SpawnerPos, Level; }
class SpawnActor { int BaseAttack, BaseDefence, BaseHp, SpawnPos, RemainHP; ActorAppearType AppearType; int StageEventTID; }
class SkillSeqInfo { int SeqID; bool IsCasterPc; int SpawnPos; bool IsTarPc; int TargetPos; ECastHitType TargetHitType;
  int SkillTID, SkillLv; ... int EffectStatType, EffectValue, EffectTID, EffectInfoTID; ECastSkillKind CastSkillKind; bool IsNpcTurn; int EffectStatckCount; }
class CastSkillResult { long Damage; bool IsCritical, IsWeakDamage, IsBreak; int ChainCount, NpcActionTID; bool IsFinishDamage;
  long CurHP; int ConditionTID; bool IsTriggerPc; int TriggerCasterPos, TriggerSkillTID; bool IsUndyingTarget; int CurBreakPoint; float ChainDamgeRate; }
class BufCoolTime { int ID; bool IsCasterPc; int CasterPos; bool IsTarPc; int TarPos, SkillTID, SkillLv, EffectTID, EffectInfoTID, EffectValue, OverlapCnt, EffectCoolTurn, Kind; EAttachType AttachType; int AppliedPhase; }
class OverDriveInfo { int Point, CurOverStep; }
class PcBattleLog { int StageTID; EStageBattleResult PlayRes; int TotalTurn; List TeamBattleLog, TeamSkillSeqLog; }
```

---

## 4. 数值表 Schema（服务器数值表结构）

数值表 = `Sailor.Table.Client.T*`（247 张），每张对应 CDN `tabledata` 里的一张表；`*_String` 为多语言文本表（列固定：`ID,Text,en_US,ja_JP,zh_CN,zh_TW,id_ID,vi,th`）。下表列出**核心数值表的完整列定义**（全部 247 张见 `meta_export/cat_table_client.txt`）。

### 4.1 角色 / 属性 / 怪物
```
TCharacter(38): ID, Name, SubName, ClassID, CharacterType, BattleType, ElementID, RoleType, GenderType,
  QualityType, QualityValue, CharacterStatID, DayEffectID, SkillGroupID, CommonMasteryGID, ElementMasteryGID,
  CharacterPieceID, ArmorAutoEquipID, AutoActionGroupID, AcquireLevel, CharacterCostumeGroupID, IsCollabo, (资源/图片列...)
TCharacterStat(29): AttackBase, DefenceBase, HPBase, AttackBaseProb, DefenceBaseProb, HPBaseProb,
  CriticalProb, CriticalDamage, HealingBonus, IncomingHealingBonus, EffectProb, EffectResist, ChainMastery,
  FireDamage, FireResist, WindDamage, WindResist, EarthDamage, EarthResist, WaterDamage, WaterResist,
  LightDamage, LightResist, DarkDamage, DarkResist, Aggro, CriticalProbResist
TNpc(19): ID, Name, ElementID, GradeValue, SkillGroupID, BgmGroupID, DisplayEffectID1/2, (资源列...)
TNpcStat(31): Level, NpcType + 与 TCharacterStat 相同的 28 项属性
TGrowthStat(8): GrowthTargetType, AttackBasePerLevel, DefenceBasePerLevel, HPBasePerLevel,
  AttackBasePerQuality, DefenceBasePerQuality, HPBasePerQuality       // 成长曲线
TGrowthQuality(15): 升品所需碎片/材料/成就
TGrowthUncap(11): 突破等级/材料/ExclusiveBonusRate
TGrowthCharacterSkill(14): 技能升级材料
TLevelConst(33): Level, UserExp, MaxStamina, CharacterExp, MemoryPieceExp(R/SR/SSR),
  ArmorExp(UC/R/SR/SSR), SummonSkillExp(R/SR/SSR), 各元素 MasteryExp, TeamExp ...   // 等级经验/上限主表
TCombatPower(7) / TCombatPowerStatValue(5): 战力换算
```

### 4.2 技能 / 效果 / Buff
```
TSkill(29): ID, GroupID, EffectInfoGID, Sequence, UnlockQualityType/Value, UnlockUncapValue, Level, LevelMax,
  SkillConditonGID, SkillProb, Name, Description, ActionCategoryType, SkillType, SkillSubType,
  SPCost, SPGainMin, SPGainMax, PreCoolTime, SkillCoolTime, SkillUseCount, SkillUseCountMax, HitCount, AttackRangeType, SkillResourceGroupID
TEffect(27): ID, GroupID, EffectType, EffectParamType, IsSoloEffect, OverlapType, OverlapLimitCount,
  EffectEndType, EffectEndValue, Tag, UndispellableType, IsCasterDeathCheck, (大量视觉/图标列...)
TEffectInfo(14): ID, GroupID, EffectConditionGID, EffectProbSkill, EffectTargetType, RoleTargetType,
  ConditionTargetFilterGID, EffectTurnCount, EffectStatType, EffectValue, EffectGrowthValue, EffectID, EffectStackCount
TCondition/TConditionEffect/TConditionSkill(11 each): SkillConditionType, TargetType, ConditionValue1/2/3, EffectApplyTimingType
TAutoAction(11): Priority, ActionProb, AutoConditionType, ConditionValue1/2, SkillSubType, AutoSelectTargetType, SelectTargetValue1/2
TBreak(10) / TOverDrive(10) / TOverDriveGetGage(6): 破防/超限（Overdrive）系统
TBattleConst(9): BattleConstType, Value1/2/3        // 配合 §5 的 TBattleConstType 枚举
```

### 4.3 装备 / 神器 / 道具 / 制作
```
TArmor(6): ArmorSetID, ArmorType, ArmorMaxLevel, ArmorMainStatGID
TArmorStat(9): ArmorStatType, StatInfoID, ArmorStatPositionType(MAIN/SUB), ArmorStatValue, ArmorStatChanceRate, ArmorStatQualityValue
TArmorEnchant(12): RequireQualityValue, ArmorSubStatSlotMaxCount, EnchantFixSubStatCount, ArmorSubStatProb1/2/3, EnchantRequireItemID/Count, ArmorSubStatGID
TArmorSet(9): SetSkillArmorCount1/2, SetSkillGroupID1/2    TArmorAutoEquip(14): 自动穿戴推荐
TGrowthArmorStat(4): ArmorStatType, ArmorStatPositionType, ArmorMainStatPerLevel
TArtifact(9): RoleType, BuffSkillGroupID, BuffSkillLevelRateGroupID, DebuffSkillGroupID, DebuffSkillLevelRateGroupID, ItemID
TArtifactCompose(14): 槽位/解锁/各稀有度概率/四职业比例    TArtifactSlot(5) / TArtifactSkillLevel(5)
TItem(33): ItemType, ItemSubType, MemoryPieceID, ArmorID, CostumeID, ArtifactID, QualityType, QualityValue, ElementID,
  EffectInfoID, DurationTime, IsStack, IsUnique, IsImmediateUse, KeywordGID, GetInfoGroupID, LimitedTime, (标志/资源列...)
TItemCraft(8): CraftItemID, MaterialItemID1, MaterialCount1, RequireItemID1, RequireCount1
TMemoryPiece(11): RoleType, AttackBase, DefenceBase, HPBase, SkillGroupID, StatSkillGroupID, UncapSkillGroupID, RequireUncapItemID, ExclusiveCharacterID
TSalvage(10): 分解产出    TInventory(8): InventoryType, MaxInventorySlot
```

### 4.4 抽卡 / 商店 / 战令 / 任务
```
TGacha(32): GachaType, GachaUseCurrencyType, GachaOpenType, GachaCountType, OnceGachaRateGroupID, TenthGachaRateGroupID,
  RewardID, PityGachaPoint, PityGachaPoint2, PointGoodsGroupID, MaxGachaCount, UseDiamondCount, Discount*, UseItemID, ItemValue, (资源列...)
TGachaRate(14): GachaRewardType, QualityValue1..5Rate, Value1..5PickUpRate       // 概率表
TGachaReward(10) / TGachaPointGoods(7) / TGachaExchange(12)
TProduct(37): ShopID, ProductType, RewardID, RewardCount, PriceItemID, PriceItemCount, ProductCount, WebShopDiaUseType,
  IsSoldOut, IsDiscount, DiscountRate, ExposureConditionType(1/2), UnlockConditionType(1/2), StartDate, EndDate, IsBonus, BonusAmount, PID, GetEventPoint, ProbInfoType
TShop(12) / TShopCategory(9) / TShopGroup(5) / TSmartPackage(10)
TMemberShipGroup(8) / TMemberShipReward(7) / TMemberShipBenefit(5)
TBattlePassGroup(18): BattlePassType, PriceCount, MaxLv, RequireExp, WeeklyMaxExp, MaxStepCount, StartDate, EndDate, AchievementGroupID, PID
TBattlePassReward(9): RequireLv, ProductType, ItemID, ItemCount, IsPremium, IsCoreReward
TAchievement(34) / TAchievementCategory(10) / TAchievementGroup(8) / TPointReward(7) / TObjective(5)
TRankingReward(10): MinRank, MaxRank, PercentageBase, IsPercentageBased, RewardGroupID
TReward(16): RewardType, SetCount, GetRate, RewardPrizeID, Amount, IsKeyReward, IsPacking, QualityValue
TRewardPrize(12): ItemID, CharacterID, SummonID, GetCount, GetRate, IsKeyItem
```

### 4.5 关卡 / 波次 / 事件
```
TStage(61): StageType, StageSubType, Chapter, DifficultyType, Stage, StageLevel, ElementID, DayEffectID,
  WaveGroupID, StageEventGroupID, ObjectiveID1/2/3, StageDistortionID, StageCostType, StageCostValue, MaxEnterCount,
  FixCharacterGroupID, FixSummonID, TurnLimit, IsLevelScaling, EnableAchievementMode, EnableAutoControl, EnableQTE,
  NextStageID, ConditionStageID, RankRewardGroupID, FirstClearRewardGroupID, RewardGroupID, OpenContentsID, (大量开关/资源列...)
TWave(17): WaveStep, SpawnPosition, IsSpawn, NpcID, NpcType, Level, BreakGroupID, NpcActionGroupID, NpcStatID, IsImmortal, AdditionalSkillID1..4
TNpcAction(21): StepGroupNumber, ConditionType, ConditionValue1..4, SkillID, SelectTargetType, SelectTargetValue1/2, PreTurnFix, Priority, TurnPriority, Repeat
TStageEvent(24): Sequence, WaveCondition, AfterTurnCondition, TurnType, StageEventType, SpawnPosition, SpawnFixCharacterID, UseSkillID, StageEndType, NextEventType, AutoActionGroupID, Delay
TFixCharacter(25): 固定队成员配置（含穿戴/等级/品质/碎片/防具全套）    TFixSummon(7)
TContents(29) / TSubContents(32) / TStageDistortion(9) / TStageRecommendSpec(6)
TInfiniteWaveEnemy(8) / TInfiniteWaveCard(20) / TInfiniteWaveMap(5) / TInfiniteWaveReward(3) / TInfiniteWaveBlessing(4)
```

### 4.6 系统 / 公会 / 派遣 / 其它
```
TGameConst(5): GameConst(key), Value1/2/3        // 配合 §5 TGameConstType 77 个键
TDispatch(12) / TDispatchReward(8) / TDispatchBonusReward(4) / TDispatchMaxCount(4) / TDispatchCategory(4)
TGuild(8): GuildCreatCost, GuildMemberMaxCount, GuildBattleMaxCount, GuildBattleMaxChapterCount
TMastery(10) / TMasteryStat(5): 元素精通成长
TRelationshipCharacter(6) / TRelationshipRewardStep(6) / TRelationshipStory(9)
TMagicScroll(6) / TMagicScrollStory(16) / TMagicScrollDialogue(11)
TMail(5) / TMailBirthday(16) / TBirthdayMail(16)   TMiniGame(4)   TTutorial(18) / TStepTutorial(13) / TTutorialList(12)
TEvent(31) / TSubEvent(6) / TLobbyBanner(12)   TURL(4): URLType, LinkURL
TStatInfo(7) / TRoleInfo(7) / TDayEffect(9) / TElement(13: FireWeak..DarkWeak 克制关系)
```

---

## 5. 游戏数值体系（枚举/全局常量）

全部位于 `Sailor.Table.Shared`（枚举字典）与 `Shared.Packet`（常量）。

### 5.1 核心枚举
```
元素 TElementType        : FIRE, WIND, EARTH, WATER, LIGHT, DARK            (6)
职业 TRoleType           : ATTACKER, DEFENDER, DEBUFFER, SUPPORTER          (4)
角色类型 TCharacterType  : HERO, COWORKER, SUMMON, NPC, COWORKERCOSTUME
品质 TQualityType        : TIER, GRADE, RARITY
防具 TArmorType          : HEAD, CHEST, PANTS, RING, AMULET
道具 TItemType(28)       : CURRENCY, GROWTH, UPGRADE, EXP, BUFF, PIECE, MEMORYPIECE, ARMOR, CHARGE,
                           RELATIONSHIP, TITLE, PROFILEICON, STAMP, DECORATION, VALUABLE, CASH,
                           CHARACTERCOSTUME, ARTIFACT, TICKET, ...
技能 TSkillType          : NORMAL, ACTIVE, PASSIVE, ULTIMATE, BREAK, ASSIST, MEMORYPIECE, ARMORSET, ARTIFACT
技能子类 TSkillSubType(40): NORMAL1/2, ACTIVE1..9, PASSIVE1..9, ULTIMATE1..4, BREAK1, ASSIST1/2,
                           MEMORYPIECE1..4, ARMORSET1/2, ARTIFACT1..4
抽卡 TGachaType          : NORMAL, PICKUP, STEP, ALWAYS, ROTATION
关卡 TStageType(20)      : ADVENTURE, GROWTH, BOSSBATTLE, SKILLUPGRADE, MAINSTORY, SUBSTORY, CHARACTERSTORY,
                           ITEMSTORY, ADVENT, TRAINING, CHARACTERBATTLE, SUMMONBATTLE, MULTIPLETEAMBATTLE,
                           STORYEVENT, GUILDBATTLE, CHARACTEREXPERIENCE, RUINS, INFINITEWAVE, ...
内容 TContentsType(18)   : HOME, ENCHANT, COMMUNITY, STORY, SHOP, GACHA, DISPATCH, DAILYMISSION, MAINMISSION,
                           BATTLE, EVENTBATTLE, TRAINING, BATTLEPASS, MAILBOX, EVENT
重置 TResetType          : DAILY, WEEKLY, MONTHLY
难度 TDifficultyType     : EASY, NORMAL, HARD, VERYHARD, STORY, QUEST, CHALLENGE
```

### 5.2 角色属性（`TCharacterStatType`，30 项）
`ATTACKBASE, DEFENCEBASE, HPBASE, ATTACKBASEPROB, DEFENCEBASEPROB, HPBASEPROB, CRITICALPROB, CRITICALDAMAGE, HEALINGBONUS, INCOMINGHEALINGBONUS, EFFECTPROB, EFFECTRESIST, CHAINMASTERY, FIREDAMAGE, FIRERESIST, WINDDAMAGE, WINDRESIST, EARTHDAMAGE, EARTHRESIST, WATERDAMAGE, WATERRESIST, LIGHTDAMAGE, LIGHTRESIST, DARKDAMAGE, DARKRESIST, AGGRO, CRITICALPROBRESIST`（与 `TCharacterStat`/`TNpcStat` 列一一对应）。

### 5.3 战斗效果（`TEffectParamType`，150 种，节选）
基础：`HIT, DOTHIT, HEALING, DOTHEAL, SHIELD, STUN, DEATH, RESURRECTION, UNDYING, INVINCIBLE, CLEANSE, DISPELBUFF, DISPELDEBUFF`；
增益/减益：`ATTACKUP/DOWN, DEFENCEUP/DOWN, HPMAXUP/DOWN, CRITICALPROBUP/DOWN, CRITICALDAMAGEUP/DOWN, EFFECTPROBUP/DOWN, EFFECTRESISTUP/DOWN, 各元素 DAMAGEUP/DOWN 与 RESISTUP/DOWN 与 RESISTPENETRATEUP/DOWN, AGGROUP/DOWN`；
超限/连携：`OVERGAGEUP, CHAINCOUNTUP, CHAINMASTERYUP/DOWN, BREAKACTION, SHIELDDESTROY`；
经验类：`USEREXP, CHARACTEREXP, ARMOREXP, MEMORYPIECEEXP, 各元素 MASTERYEXP, STAMINA`。
配套：`TEffectType`(HIT/HEAL/BUFF/DEBUFF/CROWDCONTROL/BREAK/ADDEXP/CAST/DOTHIT/DOTHEAL/DOTSPUP)、`TEffectTargetType`(29)、`TEffectStatType`(17)、`TOverlapType`、`TConditionType`(39)、`TSkillConditionType`(41)。

### 5.4 全局常量键
- `TGameConstType`（77 键，表 `TGameConst`）：`STAMINAREGENTIMESEC, STAMINALIMITPOINT, STAMINACHARGECURRENCYCOST1..3, STAMINADAILYCHARGEMAXCOUNT, 各元素 SUMMONPROB, CHARACTEREXPCOSTRATE, MEMORYPIECEEXPCOSTRATE, ARMOREXPCOSTRATE, RELATIONSHIPRANKCOUNT, DISPATCHCHARACTERCOUNT, DAILYRESETTIME, SHOPRESETTIME, GUILDBATTLETICKETAMOUNT, GUILDBATTLETURNLIMIT, SWEEPMAXCOUNT, INFINITEWAVEREVIVETIMESEC, INFINITEWAVESEASON, INFINITEWAVEMAXWAVE, TEAMENHANCEMAXLEVEL, TEAMEXPCOSTRATE, ...`
- `TBattleConstType`（24 键，表 `TBattleConst`）：`ATTACKCORRECTION, DEFENCECORRECTION, LEVELCORRECTION, HEALCORRECTION, DAMAGEPERCHAIN, ASSISTSTATCORRECTION, SKILLPOINTGET, SKILLPOINTMAX, SKILLPOINTSTART, USERMAXLEVEL, CHARACTERMAXLEVEL, CHARACTERSKILLMAXLEVEL, MEMORYPIECE(R/SR/SSR)MAXLEVEL, RELATIONSHIPMAXLEVEL, GUILDMAXLEVEL, BREAKDAMAGERATE, ...`（伤害公式参数全部在此）
- `Shared.Packet.ConstTid`（58 个固定 TID）：`ITEM_CURRENCY_GOLD, ITEM_CURRENCY_DIA, ITEM_CURRENCY_CASH, ITEM_CURRENCY_PRIZM_DIA, ITEM_STAMINA, ITEM_SUB_STAMINA, ITEM_GUILD_BATTLE_TICKET, ITEM_CURRENCY_FRIEND_POINT, ITEM_RUINS_DISPATCH_TICKET, ITEM_CURRENCY_ENCHANTING, ITEM_CURRENCY_ALWAYS_GACHA_POINT, MASTERY_COMMON/FIRE/WIND/EARTH/WATER/LIGHT/DARK, ...`
- 装备槽 `ConstEquipItemSlot`: `MEMORY_PIECE, HEAD, CHEST, PANTS, RING, AMULET, COSTUME`；神器槽 `ConstEquipArtifactSlot`: `ARTIFACT1/2/3`。
- 队伍布局 `TeamConst`: `ENTRY_GUEST_0, ENTRY_HERO_1, ENTRY_COWORKER_2..5, ENTRY_PET_1`（5 角色 + 1 宠物 + 1 客串位）。
- 抽卡 `GachaConst`: `COUNT_ONCE=1, COUNT_TENTH=10, TUTORIAL_TID, ALWAYS_TID`。
- UID 段 `TeamPresetConst`: `CHAR_START_UID/END_UID, PET_START_UID/END_UID, MEMORY_PIECE_START_UID/END_UID, EQUIPMENT_START_UID/END_UID`（服务端分配 UID 时须遵循分段）。

---

## 6. 错误码（`Shared.Packet.ErrorCode`，248 个）

所有 `*Res` 通过 `PacketRes.ErrorCode` 返回。分区段（分区首项为分类标记，`value__` 为枚举底层字段，不是真实码）：

```
通用:  SUCCEED, COMMON, INVALID_VERSION, INVALID_TABLE_VERSION, DB_CONDITION_ERROR, FAILED_CREATE_USER,
       FAILED_LOGIN, REQUIRED_LOGIN, SERVER_INNER_ERROR, INVALID_TID, INVALID_PARAM, INVALID_ACCOUNT,
       NOT_FIND_USER, DUPLICATE_LOGIN, PROGRESS_MAINTENANCE, BLOCKED_ACCESS_USER, UNCHECKED_APP_GUARD,
       APP_UPDATE_VERSION, TABLE_UPDATE_VERSION, NOT_LOAD_USER_DATA, ...
CHARACTER: FAILED_CREATE_CHARACTER, NOT_FIND_CHARACTER, FAILED_CHARACTER_EQUIP, ALREADY_GET_CHARACTER, ...
SKILL:    INVALID_SKILL_TID, NOT_YET_SKILL_COOLTIME, MAX_USED_SKILL_COUNT
STAGE:    NOT_ENOUGH_STAMINA, REQUIRE_STAGE_ENTER, NOT_ALL_KILLED_NPC, DIFFERENT_WAVE, EMPTY_ENTRY_TEAM,
          NOT_FIND_STAGE, NOT_ENOUGHT_SP, ENTERED_STAGE, NOT_ENOUGH_OVER_DRIVE, MAX_USED_ENTER_COUNT, ...
ITEM / EQUIPMENT / MEMORY_PIECE / PET / ARTIFACT: FAILED_*_INC_EXP, NOT_FIND_*, NOT_ENOUGH_*_EMPTY_AMOUNT, *_LOCK ...
GACHA:    GACHA_INVALID_MAX_COUNT, NOT_ENOUGH_GACHA_POINT, GACHA_PERIOD_EXPIRE, GACHA_HAS_NOT_ENDED ...
SHOP:     FAILED_SHOP_BUY_REASON_PRODUCT_SOLDOUT, FAILED_VERIFY_RECEIPT, ALREADY_SHOP_BUY_COMPLETE, IAP_PURCHASE_* ...
GUILD:    ALREADY_GUILD_JOIN_MEMBER, GUILD_MEMBER_FULL, NOT_YET_GUILD_JOIN_COOLTIME, DUPLICATE_GUILD_NAME ...
FRIEND / DISPATCH / RUINS_DISPATCH / MINIGAME / INFINITE_WAVE / TEAM_ENHANCE / SHADOW_ALL_BREAK / GAMEGUARD ...
```
另有 `Shared.Packet.HiveErrorCode`（14 个，Hive 平台层）与 `CommonDef`/Chat 层 `errorCode` 字段。完整列表见 `meta_export/cat_const.txt`。

---

## 7. URL / 配置常量

```
# 引导 / 业务服
game-rpc   : https://sailor-live-game.qpyou.cn/{Controller}/{Action}         (POST, Protobuf JsonPacket)
serverinfo : https://sailor-fn.qpyou.cn/sailor/serverinfo/serverinfo.json
测试/QA 服 : https://sailor-test01.qpyou.cn:5140 | :5141 | https://sailor-qa.qpyou.cn:5140   (host:port 模板 https://{0}:{1})

# CDN（无鉴权静态资源 / 数值表）
tabledata  : https://sailor-fn.qpyou.cn/sailor/tabledata/{track}_{version}/{platform}/version.json   (→ 各表 bundle)
serverdata : https://sailor-fn.qpyou.cn/sailor/serverdata/Global/{track}_{version}/{platform}/<bundle>
webshop    : https://sailor-fn.qpyou.cn/sailor/webshop/showwebshop.json
minigame   : https://sailor-fn.qpyou.cn/sailor/minigame/showminigame.json
coupon     : https://sailor-fn.qpyou.cn/sailor/coupon/showcoupon.json
locale     : https://sailor-fn.qpyou.cn/sailor/Locale/...
shop(web)  : https://shop.withhive.com/starsailors

# Hive 平台
timezone   : https://timezone.qpyou.cn/public/api/getCountryCodeByIp  (备: timezone.globalwithhive.com)
aas gw     : https://api-gspus.qpyou.cn/gateway.php   (二进制私有协议, 设备认证/反作弊)

# 其它平台:  provision / auth / promotion / notification / analytics-log.withhive.com (见 REVERSE_ANALYSIS.md §3)
# 开发者残留(内网, 复刻无需):  panana.iptime.org:5139/5142/5150, :6541/Log/LogMsg, 192.168.0.52:8080/Tables, 111panana.iptime.org/upload
```

平台/枚举常量：`EAppPlatformType{APPLE,GOOGLE,APPLE_TEST,PC_WINDOWS}`、`EIapMarketID{APPLE,GOOGLE,PG}`、`AppGuard` 字符串 `Character/AppGuardValify`、`[Sailor] AppGuard SetAuthServer/SetUniqueClientId/SetUserId`、`com.com2us.security.AppGuardPlugin`。

---

## 8. 聊天 / 公会 TCP 协议（Protobuf over AES256 TCP）

连接：`ConnectServerInfoRes.ChattingServerIp:ChattingServerPort`；`GuildImmediateJoinRes.ChatServerChannel` 给频道。
分包：`RemoteClient.NetDef{ HeaderSize, PACKET_LEN, ENCRYPTION }` + `SimpleProtocolFilter{HEADER_SIZE}`（长度前缀），`Aes256` 解密后得 `RecvPacket{ int PacketID; byte[] RecvMsg(=Protobuf) }`。

- **端→服 `C2Chat.ID`**: `FriendChatting, GuildMemChatting, GuildChatting, RegisterUser, GuildSysChatting, PingPong, GameGuardValidGmi`。
  例：`C2Chat.GuildMemChattingNoti{ long RecvSUID; string Msg; int ItemID, FixTID, Level, Title, Icon, Border; RoleType; string LangCode }`、`C2Chat.PingPongReq{ long Time }`、`C2Chat.GameGuardValidGmiReq{ long SUID; bytes Gmi; int GmiSize }`。
- **服→端 `Chat2C.ID`**（32 种推送）: `FriendChatting, GuildMemChatting, GuildChatting, GuildSysChatting, FriendAdd/Delete, GuildAcceptJoin, GuildMemberKick, UpdateAchievement, GuildSysMessage, GuildMemBattleReport, DoubleLogin, Notify, Kick, GuildJoinRequestReject, FriendProfileUpdate, FriendRecvRequestReject, ChatRateLimiter, EventUpdate, MailboxUpdate, ShopOnOffUpdate, BattlePassUpdate, SmartPkgReset, FriendPointStatusUpdate, ChatBotUpdate, GameGuardValidGmi, InfiniteWavePeerBless`。
  例：`Chat2C.NotifyMessageNoti`/`KickMessageNoti` 含 8 语文本（KoKR/EnUS/IdID/ViVN/ThTH/JaJP/ZhCN/ZhTW）；`Chat2C.DoubleLoginNoti{ int ErrorCode }`（挤号）。

---

## 9. 服务端复刻实现建议（基于真实类型）

### 9.1 技术选型与骨架
- **主游戏服**：HTTP(S) 框架（.NET 最省力，可直接复用这些 C# 结构；或 FastAPI/Express），路由 `POST /{Controller}/{Action}`。
  - 实现 Protobuf `JsonPacket` 信封：收包 → 解 protobuf 取 `PacketID`+`BytesData` → Newtonsoft JSON 反序列化为对应 `*Req` → 处理 → 封 `*Res`(JSON)→`JsonPacket`→protobuf 返回。
  - 复用 §6 的 `ErrorCode` 作为统一返回码（`PacketRes.ErrorCode`）。
- **聊天/公会服**：独立 TCP 监听，长度前缀分包 + AES256 + Protobuf（`C2Chat`/`Chat2C`）。初期可仅实现 `RegisterUser`/`PingPong`/`KeepAlive` 与公会/好友推送。
- **CDN/数值表**：直接反代或镜像 `sailor-fn.qpyou.cn`（无鉴权静态文件），数值表 `version.json` → bundle，用 UnityPy 读 TypeTree 得 `T*` 表（列名已由本报告 §4 给出，便于校验/改表）。

### 9.2 落地优先级（最小可玩闭环）
1. **引导**：`/Character/ServerInfo`(protobuf) → 返回自建 Game/Chat ip:port。`Version/Check`、`Common/KeepAlive`、`Character/AppGuardValify`(回成功)。
2. **登录链**：`Character/Login`(`LoginAccountRes.AccountData`) → `Character/CreateChar`/`LoadChar`(构造 `LoadUserDataRes` 64 字段，可先给最小合法空集) → `LoadStage` → `LoadCharFinish`。
3. **主城 Data**：`DataSync/*`、`Profile/ProfileGet`、`Mailbox/List`、`Shop/*`(读 `TProduct`/`TShop`)。
4. **养成**：`Item/Equip`、`CharacterGrowth/*`、`Gacha/Use`(按 `TGacha`+`TGachaRate` 概率发 `RewardBundle`)。
5. **战斗**：`Stage/EnterStage`→`StartWave`→`StartTurn`(按 `Attack`/`SkillSeqInfo`/`CastSkillResult` 结算，公式参数取 `TBattleConst`)→`EndWave`(发 `EndWaveRes` 奖励)。可先做 `Stage/AutoClear` 扫荡（结算最简单）。

### 9.3 关键注意点
- **UID 分段**：角色/宠/碎片/装备 UID 必须落在 `TeamPresetConst` 的 `*_START_UID.._END_UID` 段内，否则客户端判定为非法。
- **时间**：所有 `*Ticks` = .NET `DateTime.Ticks`（100ns 自 0001-01-01）。重置时间读 `TGameConst.DAILYRESETTIME`/`SHOPRESETTIME`。
- **货币/资源 TID** 用 `ConstTid` 固定值（GOLD/DIA/CASH/STAMINA 等），不要臆造。
- **AppGuard/GameGuard**：`IsUsedGameGuard`/`GameGuardGmi`/`CheckAppGuardReq` 为 Hercules 反作弊校验，私服可对 `Character/AppGuardValify` 回 `AppGuardStatus=OK` 绕过（若客户端强依赖，需 Frida/so patch）。
- **Cheat 接口**：96 个 `Cheat*`（如 `CheatNowWin`/`CheatStageClear`/`CheatItemReward`）在正式包仍存在，仅限内网——复刻时可用于造数/调试，但对外必须鉴权屏蔽。

---

## 10. 附录：产物清单（`E:\gameqifei\dumped\meta_export\`）

| 文件 | 内容 |
|---|---|
| `types.jsonl` / `methods.jsonl` / `strings.jsonl` | CLI 全量导出（22433 / 160295 / 24036） |
| `fields_by_index.tsv` | 自研解析器导出：每个类型的全部字段名（按类型索引） |
| `master.tsv` | 合并表：index, image, namespace, name, field/method 数, 清洗后字段名 |
| `cat_req.txt` / `cat_res.txt` | 348 Req / 322 Res 完整字段 |
| `cat_datadef.txt` | `SharedDataDef` 148 结构 |
| `cat_table_client.txt` / `cat_table_shared.txt` / `cat_table_local.txt` | 数值表 schema 与枚举 |
| `cat_const.txt` | `Shared.Packet` 常量/枚举/错误码/奖励包 |
| `cat_commondef.txt` / `cat_chat.txt` | Protobuf 信封 / 聊天协议 |
| `routes.txt` | 全部 `{Controller}/{Action}` 路由字符串 |
| `parse_fields.ps1` / `build_props.ps1` / `dump_all.ps1` / `dump_category.ps1` | 可复用脚本 |

> 本报告所有结构均来自**运行时解密 metadata 的精确解析**（字段名非推断，类型按命名约定标注）。数值表的**具体数值**仍需下载 CDN `tabledata` bundle（本报告给出的是其 schema/列定义）。

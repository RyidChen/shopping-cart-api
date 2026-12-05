# ShoppingCart.Api

購物車專案的會員 API。使用 **.NET 10＋ASP.NET Core Identity＋PostgreSQL**，搭配前台的 HttpOnly Cookie 登入；可用 Docker 部署到 Render，資料庫放在 Neon 或其他 PostgreSQL 服務。

本次包含註冊、登入、登出與查詢目前會員，不含前台註冊頁、Email 驗證、忘記密碼或第三方登入。

## 檔案

| 檔案 | 責任 |
|---|---|
| `Program.cs` | 註冊資料庫、Identity、Cookie、CORS、限流；依編號註解閱讀即可 |
| `Controllers/AuthController.cs` | 四個會員 API 的操作流程 |
| `Contracts/AuthRequests.cs` | 前台能傳入的欄位、欄位驗證及可回傳的會員資料 |
| `Models/ApplicationUser.cs` | 繼承 Identity 會員，補上姓名 |
| `Data/ApplicationDbContext.cs` | EF Core 與會員資料表的入口 |
| `Middleware/BrowserRequestMiddleware.cs` | 核對寫入請求的自訂標頭與可信來源 |
| `ShoppingCart.Api.http` | 可在 Visual Studio／REST Client 執行的 HTTP 範例 |

Controller 直接使用 Identity 的 `UserManager` 與 `SignInManager`；目前不另外建立 Service／Repository，避免為簡單流程增加轉接層。

### 會員訂單 API

| 方法 | 路徑 | 行為 |
| --- | --- | --- |
| POST | `/api/orders` | 建立自己的訂單，回傳 201；同一會員與 `requestId` 重試回傳原訂單（200） |
| GET | `/api/orders?page=1` | 自己的訂單，由新到舊，每頁 20 筆，回傳 `{ orders, hasMore }` |
| GET | `/api/orders/{orderNumber}` | 自己的訂單摘要；不存在或屬於其他會員一律回傳 404 |

三個端點都需要有效的會員 Cookie 與 `X-Expected-Member-Id`（登入回應的 id）。標頭只用來拒絕跨分頁切換帳號造成的身分不一致，訂單歸屬始終由 Cookie 判定。寫入沿用 `X-Requested-With: XMLHttpRequest` 與可信 Origin 檢查。送單包含 `requestId`（UUID）、`expectedSubtotal`、`details`（收件資料與付款方式）及 `items`（商品 ID、數量、規格）。金額由 `Data/OrderCatalog.cs` 核算；與前台確認的金額不符時回傳 409。已建立的訂單若以相同 ID 改內容重試，回傳 `409 order_already_exists`，不改寫原單。正式訂單資料存在 PostgreSQL，查詢回應不包含配送個資。

型錄仍是靜態版本，若調整前台商品，請同步後端型錄。現在只檢查單筆訂單的數量上限，未實作全站扣庫存、出貨或線上扣款。原有 PostgreSQL 啟動時需具備建立訂單表與索引的權限。

## API

所有 POST 請求都須帶：`X-Requested-With: XMLHttpRequest`。有 JSON 本文時另加 `Content-Type: application/json`。

| 方法 | 路徑 | 輸入 | 成功回應 |
|---|---|---|---|
| POST | `/api/auth/register` | name、email、password、confirmPassword | 201＋會員資料；不自動登入 |
| POST | `/api/auth/login` | email、password | 200＋會員資料，設定 Cookie |
| GET | `/api/auth/me` | 登入 Cookie | 200＋會員資料；未登入回傳 401 |
| POST | `/api/auth/logout` | 登入 Cookie，可省略本文 | 204，清除目前瀏覽器 Cookie；可重複呼叫 |

會員資料只有以下欄位，不會回傳密碼或雜湊：

```json
{ "id": "會員識別碼", "name": "會員名稱", "email": "member@example.com" }
```

註冊需要姓名（最多 20 字）、有效 Email、兩次一致的密碼。密碼 8～20 字元，包含大小寫英文字母及數字；不強制符號，也不會修剪密碼空白。Email 不分大小寫；姓名與 Email 會移除前後空白。

錯誤採用 ProblemDetails JSON；欄位驗證另含 `errors`。常見狀態碼：400 欄位／標頭錯誤、401 未登入或帳密不正確、403 不可信來源、409 Email 已註冊、429 請求過於頻繁。錯誤登入五次會暫時鎖定五分鐘。

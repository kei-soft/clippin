using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;

namespace ClipPin;

/// <summary>
/// 클립보드 기록 한 건. 텍스트 또는 이미지이며, 고정(pin) 여부·그룹을 가진다.
/// 목록 UI의 바인딩 대상이라 일부 속성은 화면 표시용 가공 값이다.
/// </summary>
public sealed class ClipItem
{
    #region 저장되는 값

    public long Id;
    /// <summary>"text" 또는 "image".</summary>
    public string Kind = "";
    /// <summary>Text: 텍스트 내용, ImagePath: PNG 파일 경로(이미지일 때), Source: 복사한 프로세스 이름.</summary>
    public string? Text, ImagePath, Source;
    public bool Pinned;
    /// <summary>고정 항목의 순번(1부터, 그룹 순서 → 그룹 안 순서). 1~9만 숫자키로 붙여넣기.</summary>
    public int Slot;
    /// <summary>고정 그룹 이름. 없으면 "고정" 그룹에 들어간다.</summary>
    public string? GroupName;
    /// <summary>비밀값 여부(자동 감지 또는 직접 지정)와 그 종류 이름. 비밀이면 목록에는 가린 문자열만 보인다.</summary>
    public bool IsSecret;
    public string? SecretKind;

    #endregion

    #region 화면 표시용 값 (XAML 바인딩)

    /// <summary>접기/펴기 단위가 되는 그룹 머리글 문자열. 고정 항목만 쓴다 (최근 목록은 그룹이 없다).</summary>
    public string Group => PinnedGroup(GroupName);

    /// <summary>그룹 이름 → 머리글 문자열. 비어 있으면 기본 "고정" 그룹. 접힘 상태를 저장하는 키로도 쓴다.</summary>
    public static string PinnedGroup(string? name) => "📌 " + (string.IsNullOrWhiteSpace(name) ? "고정" : name.Trim());

    /// <summary>숫자키 슬롯 표시. 1~9 밖이면 빈 문자열.</summary>
    public string SlotText => Slot is >= 1 and <= 9 ? Slot.ToString() : "";

    /// <summary>한 줄 미리보기. 공백·줄바꿈을 접고 200자로 자른다. 비밀 항목은 내용을 가리고 종류만 보인다.</summary>
    public string Preview
    {
        get
        {
            if (IsSecret && Kind == "text") return SecretDetector.Mask(Text, SecretKind);
            var s = Kind == "image" ? "[이미지]" : string.Join(' ', (Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return s.Length > 200 ? s[..200] + "…" : s;
        }
    }

    BitmapImage? thumb;

    /// <summary>이미지 썸네일(폭 96px로 디코딩). 처음 접근할 때 한 번만 만든다. 파일이 없거나 깨졌으면 null.</summary>
    public BitmapImage? Thumb
    {
        get
        {
            if (ImagePath == null) return null;
            try
            {
                if (thumb != null) return thumb;
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad; // 파일 잠금 방지
                b.DecodePixelWidth = 96;
                b.UriSource = new Uri(ImagePath);
                b.EndInit();
                b.Freeze();
                return thumb = b;
            }
            catch { return null; }
        }
    }

    #endregion
}

/// <summary>
/// SQLite 저장소. 모든 호출은 UI 스레드에서 이뤄진다는 전제로 연결 하나를 계속 열어 둔다.
/// 이미지 파일은 DB가 아니라 <see cref="ImageDir"/>에 PNG로 두고 경로만 저장한다.
/// </summary>
sealed class Store
{
    #region 경로와 필드

    /// <summary>데이터 폴더: %APPDATA%\ClipPin. 개발·시험용으로 CLIPPIN_DATA 환경 변수로 바꿀 수 있다.</summary>
    public static readonly string Dir = Environment.GetEnvironmentVariable("CLIPPIN_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClipPin");
    public static readonly string ImageDir = Path.Combine(Dir, "images");

    readonly SqliteConnection db;
    readonly Settings settings;
    DispatcherTimer? expiryTimer;   // 가장 이른 비밀 항목 만료 시각에 한 번 울리는 타이머 (주기적으로 돌지 않는다)

    /// <summary>만료된 비밀 항목을 지웠을 때 (열려 있는 목록을 새로 그리라는 신호).</summary>
    public event Action? SecretsExpired;

    #endregion

    #region 초기화와 SQL 보조

    public Store(Settings settings)
    {
        this.settings = settings;
        Directory.CreateDirectory(ImageDir);
        db = new SqliteConnection($"Data Source={Path.Combine(Dir, "clip.db")}");
        db.Open();
        Exec("""
            CREATE TABLE IF NOT EXISTS items(
              id INTEGER PRIMARY KEY, kind TEXT NOT NULL, text TEXT, image_path TEXT,
              hash TEXT NOT NULL UNIQUE, source_app TEXT,
              pinned INTEGER NOT NULL DEFAULT 0, pin_order INTEGER, used_at INTEGER NOT NULL)
            """);
        // v1 DB에는 없는 컬럼. 이미 있으면 SQLite가 예외를 던지므로 무시
        // (예전 버전이 만든 label(별칭) 컬럼은 더 이상 쓰지 않고 그대로 둔다)
        // is_secret: 비밀값 여부, secret_kind: 종류 이름, expire_at: 자동 삭제 시각(Unix 밀리초, 고정하지 않은 비밀 항목만)
        foreach (var col in new[] { "group_name TEXT", "is_secret INTEGER NOT NULL DEFAULT 0", "secret_kind TEXT", "expire_at INTEGER" })
            try { Exec("ALTER TABLE items ADD COLUMN " + col); } catch (SqliteException) { }
    }

    /// <summary>매개변수가 채워진 명령을 만든다. null은 DBNull로 바꾼다. 호출한 쪽이 Dispose한다.</summary>
    SqliteCommand Cmd(string sql, (string, object?)[] p)
    {
        var c = db.CreateCommand();
        c.CommandText = sql;
        foreach (var (k, v) in p) c.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return c;
    }

    /// <summary>결과가 필요 없는 SQL 실행.</summary>
    void Exec(string sql, params (string, object?)[] p)
    {
        using var c = Cmd(sql, p);
        c.ExecuteNonQuery();
    }

    /// <summary>현재 시각(Unix 밀리초). used_at 정렬 기준.</summary>
    static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    #endregion

    #region 추가·조회

    /// <summary>
    /// 같은 해시가 있으면 used_at만 갱신(중복 제거). 추가 후 오래된 항목을 정리한다.
    /// secretKind가 있으면 비밀 항목으로 저장하고 자동 삭제 시각을 정한다.
    /// 이미 있는 항목을 다시 복사하면 기존 비밀 여부를 그대로 따른다 (사용자가 직접 해제한 항목이 다시 비밀이 되지 않게).
    /// 이미 있는 비밀 항목(고정 아님)은 다시 복사한 시점부터 만료 시간을 새로 센다.
    /// </summary>
    public void Add(string kind, string? text, string? imagePath, string hash, string? source, string? secretKind = null)
    {
        var now = Now();
        Exec("""
            INSERT INTO items(kind,text,image_path,hash,source_app,used_at,is_secret,secret_kind,expire_at)
            VALUES($k,$t,$i,$h,$s,$u,$sec,$sk,CASE WHEN $sec=1 THEN $ex END)
            ON CONFLICT(hash) DO UPDATE SET used_at=$u,
              expire_at=CASE WHEN is_secret=1 AND pinned=0 THEN $ex ELSE expire_at END
            """,
            ("$k", kind), ("$t", text), ("$i", imagePath), ("$h", hash), ("$s", source), ("$u", now),
            ("$sec", secretKind != null ? 1 : 0), ("$sk", secretKind), ("$ex", ExpireAt(now)));
        Prune();
        ScheduleExpiry();
    }

    /// <summary>
    /// 목록 조회. 고정 항목이 먼저(고정 순서대로), 그 뒤에 최근 사용 순이다.
    /// query가 비어 있지 않으면 텍스트에서 부분 일치하는 항목만 가져온다. 최대 300건.
    /// 비밀 항목은 검색 결과에서 제외한다 (검색어를 넣어 가린 내용을 캐내는 것을 막는다).
    /// 고정 슬롯 번호는 화면에 보이는 순서(그룹 순서 → 그룹 안 순서)로 매기며, 검색으로 걸러도 바뀌지 않는다.
    /// 그룹의 순서는 그 그룹에서 가장 먼저 고정한 항목의 순서를 따른다.
    /// 만료 시각이 지난 비밀 항목은 조회 전에 먼저 지운다 (타이머가 못 울린 경우 대비: 절전 등).
    /// </summary>
    public List<ClipItem> List(string query)
    {
        PurgeExpired();
        var r = new List<ClipItem>();
        using var c = Cmd("""
            WITH pg AS (
              SELECT p.id,
                ROW_NUMBER() OVER (
                  ORDER BY (SELECT MIN(z.pin_order) FROM items z
                            WHERE z.pinned=1 AND COALESCE(z.group_name,'')=COALESCE(p.group_name,'')),
                           p.pin_order) AS slot
              FROM items p WHERE p.pinned=1)
            SELECT a.id,a.kind,a.text,a.image_path,a.source_app,a.pinned,IFNULL(pg.slot,0),a.group_name,a.is_secret,a.secret_kind
            FROM items a LEFT JOIN pg ON pg.id=a.id
            WHERE $q='' OR (a.is_secret=0 AND a.text LIKE '%'||$q||'%')
            ORDER BY a.pinned DESC, a.pin_order, a.used_at DESC LIMIT 300
            """, [("$q", query)]);
        using var rd = c.ExecuteReader();
        while (rd.Read())
            r.Add(new ClipItem
            {
                Id = rd.GetInt64(0), Kind = rd.GetString(1),
                Text = rd.IsDBNull(2) ? null : rd.GetString(2),
                ImagePath = rd.IsDBNull(3) ? null : rd.GetString(3),
                Source = rd.IsDBNull(4) ? null : rd.GetString(4),
                Pinned = rd.GetInt32(5) == 1, Slot = rd.GetInt32(6),
                GroupName = rd.IsDBNull(7) ? null : rd.GetString(7),
                IsSecret = rd.GetInt32(8) == 1, SecretKind = rd.IsDBNull(9) ? null : rd.GetString(9),
            });
        return r;
    }

    /// <summary>지금까지 쓴 그룹 이름 목록 (그룹 창의 선택지).</summary>
    public List<string> Groups()
    {
        var r = new List<string>();
        using var c = Cmd("SELECT DISTINCT group_name FROM items WHERE group_name IS NOT NULL ORDER BY 1", []);
        using var rd = c.ExecuteReader();
        while (rd.Read()) r.Add(rd.GetString(0));
        return r;
    }

    #endregion

    #region 고정·그룹·사용 기록

    /// <summary>그룹을 저장. 빈 문자열은 NULL(= 기본 "고정" 그룹)로 저장한다.</summary>
    public void SetGroup(long id, string? group) =>
        Exec("UPDATE items SET group_name=NULLIF(TRIM($g),'') WHERE id=$id", ("$g", group ?? ""), ("$id", id));

    /// <summary>붙여넣은 항목의 사용 시각을 갱신해 최근 목록 맨 위로 올린다.</summary>
    public void Touch(long id) => Exec("UPDATE items SET used_at=$u WHERE id=$id", ("$u", Now()), ("$id", id));

    /// <summary>
    /// 고정(맨 뒤 순서로 추가) 또는 해제. 비밀 항목은 고정하면 자동 삭제 대상에서 빠지고
    /// (사용자가 일부러 남긴 것), 고정을 풀면 그 시점부터 만료 시간을 새로 센다.
    /// </summary>
    public void SetPinned(long id, bool pin)
    {
        Exec(pin
            ? "UPDATE items SET pinned=1, pin_order=(SELECT IFNULL(MAX(pin_order),0)+1 FROM items), expire_at=NULL WHERE id=$id"
            : "UPDATE items SET pinned=0, pin_order=NULL, expire_at=CASE WHEN is_secret=1 THEN $ex END WHERE id=$id",
            ("$id", id), ("$ex", ExpireAt(Now())));
        ScheduleExpiry();
    }

    /// <summary>
    /// 항목을 비밀로 지정하거나 해제한다 (자동 감지를 고치는 용도: 놓친 것은 지정, 잘못 잡은 것은 해제).
    /// 텍스트 항목만 가능하다. 지정하면 종류는 "직접 지정"이고 (고정이 아니면) 자동 삭제 시각이 정해진다.
    /// </summary>
    public void SetSecret(long id, bool secret)
    {
        Exec(secret
            ? "UPDATE items SET is_secret=1, secret_kind='직접 지정', expire_at=CASE WHEN pinned=0 THEN $ex END WHERE id=$id AND kind='text'"
            : "UPDATE items SET is_secret=0, secret_kind=NULL, expire_at=NULL WHERE id=$id",
            ("$id", id), ("$ex", ExpireAt(Now())));
        ScheduleExpiry();
    }

    /// <summary>같은 그룹 안에서 고정 항목을 위(-1)/아래(+1) 이웃과 순서 교환.</summary>
    public void MovePin(long id, int dir)
    {
        // 이웃과 내 순서값을 먼저 읽어 두고, 두 번의 UPDATE로 맞바꾼다
        // (한 문장에서 서로의 값을 참조하면 갱신 순서에 따라 결과가 달라진다)
        // 이웃은 같은 그룹에서만 찾는다: 다른 그룹과 바꾸면 화면에 보이는 순서가 그대로라 아무 일도 안 일어난 것처럼 보인다
        long nid, nord, myord;
        using (var c = Cmd($"""
            SELECT id, pin_order, (SELECT pin_order FROM items WHERE id=$id) FROM items
            WHERE pinned=1 AND pin_order {(dir < 0 ? "<" : ">")} (SELECT pin_order FROM items WHERE id=$id)
              AND COALESCE(group_name,'')=COALESCE((SELECT group_name FROM items WHERE id=$id),'')
            ORDER BY pin_order {(dir < 0 ? "DESC" : "ASC")} LIMIT 1
            """, [("$id", id)]))
        using (var rd = c.ExecuteReader())
        {
            if (!rd.Read()) return; // 끝에 있어서 이웃이 없음
            (nid, nord, myord) = (rd.GetInt64(0), rd.GetInt64(1), rd.GetInt64(2));
        }
        Exec("UPDATE items SET pin_order=$o WHERE id=$id", ("$o", nord), ("$id", id));
        Exec("UPDATE items SET pin_order=$o WHERE id=$id", ("$o", myord), ("$id", nid));
    }

    #endregion

    #region 삭제와 정리

    /// <summary>항목과 (이미지라면) 이미지 파일을 삭제.</summary>
    public void Delete(long id)
    {
        using (var c = Cmd("SELECT image_path FROM items WHERE id=$id", [("$id", id)]))
            DeleteFile(c.ExecuteScalar() as string);
        Exec("DELETE FROM items WHERE id=$id", ("$id", id));
    }

    /// <summary>고정하지 않은 항목을 모두 지운다 (이미지 파일 포함, 고정 항목은 유지). 지운 개수를 돌려준다.</summary>
    public int ClearUnpinned()
    {
        using (var c = Cmd("SELECT image_path FROM items WHERE pinned=0 AND image_path IS NOT NULL", []))
        using (var rd = c.ExecuteReader())
            while (rd.Read()) DeleteFile(rd.GetString(0));
        int n;
        using (var c = Cmd("DELETE FROM items WHERE pinned=0", [])) n = c.ExecuteNonQuery();
        ScheduleExpiry(); // 지워진 비밀 항목의 만료 타이머 정리
        return n;
    }

    /// <summary>고정되지 않은 항목 중 최근 KeepRecent개를 넘는 것을 지운다. 고정 항목은 항상 남긴다.</summary>
    void Prune()
    {
        var old = $"""
            FROM items WHERE pinned=0 AND id NOT IN
              (SELECT id FROM items WHERE pinned=0 ORDER BY used_at DESC LIMIT {Math.Max(1, settings.KeepRecent)})
            """;
        // 지워질 행의 이미지 파일을 먼저 지운 뒤 행을 삭제한다
        using (var c = Cmd("SELECT image_path " + old + " AND image_path IS NOT NULL", []))
        using (var rd = c.ExecuteReader())
            while (rd.Read()) DeleteFile(rd.GetString(0));
        Exec("DELETE " + old);
    }

    /// <summary>파일 삭제 실패(다른 프로세스가 사용 중 등)는 무시한다. 고아 파일이 남을 뿐이다.</summary>
    static void DeleteFile(string? path)
    {
        try { if (path != null) File.Delete(path); } catch (IOException) { }
    }

    #endregion

    #region 비밀 항목 자동 만료

    /// <summary>now 시점에 저장한 비밀 항목의 삭제 시각. 설정이 0분이면 null(자동 삭제 안 함).</summary>
    long? ExpireAt(long now) => settings.SecretExpireMinutes > 0 ? now + settings.SecretExpireMinutes * 60_000L : null;

    /// <summary>만료 시각이 지난 비밀 항목을 지운다 (고정한 항목은 대상이 아님). 지운 개수를 돌려준다. 비밀은 텍스트뿐이라 이미지 파일은 없다.</summary>
    int PurgeExpired()
    {
        using var c = Cmd("DELETE FROM items WHERE is_secret=1 AND pinned=0 AND expire_at IS NOT NULL AND expire_at<=$now", [("$now", Now())]);
        return c.ExecuteNonQuery();
    }

    /// <summary>
    /// 가장 이른 만료 시각에 맞춰 타이머를 다시 건다. 만료할 항목이 없으면 타이머도 없다.
    /// 주기적으로 깨어나는 방식이 아니라서 비밀 항목이 없을 땐 아무 비용이 없다.
    /// </summary>
    public void ScheduleExpiry()
    {
        expiryTimer ??= CreateExpiryTimer();
        expiryTimer.Stop();

        long? next;
        using (var c = Cmd("SELECT MIN(expire_at) FROM items WHERE is_secret=1 AND pinned=0 AND expire_at IS NOT NULL", []))
            next = c.ExecuteScalar() is long at ? at : null;
        if (next is not { } due) return;

        // 이미 지났어도 1초는 둔다. 너무 먼 시각은 하루 뒤에 다시 계산한다
        var ms = Math.Clamp(due - Now() + 200, 1000, 24L * 3600 * 1000);
        expiryTimer.Interval = TimeSpan.FromMilliseconds(ms);
        expiryTimer.Start();
    }

    DispatcherTimer CreateExpiryTimer()
    {
        var t = new DispatcherTimer();
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (PurgeExpired() > 0) SecretsExpired?.Invoke();
            ScheduleExpiry();
        };
        return t;
    }

    /// <summary>
    /// 시작할 때와 "비밀 항목 보관 시간" 설정이 바뀔 때 부른다: 고정하지 않은 비밀 항목의 만료 시각을
    /// 마지막 사용 시각 기준으로 다시 계산하고, 이미 지난 것은 지우고, 타이머를 새로 건다.
    /// </summary>
    public void RefreshExpiry()
    {
        Exec("UPDATE items SET expire_at=CASE WHEN $m>0 THEN used_at+$m*60000 END WHERE is_secret=1 AND pinned=0",
            ("$m", settings.SecretExpireMinutes));
        if (PurgeExpired() > 0) SecretsExpired?.Invoke();
        ScheduleExpiry();
    }

    #endregion
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;

namespace ZhiTi.Data;

/// <summary>
/// 本地 SQLite 字体索引与元数据仓储：
/// 开启 WAL 日志模式，内置 FTS5 trigram 中英文全文索引（少于 3 字自动回退 LIKE），
/// 管理字体源、文件/字面、静态与智能集合、标签、重复/损坏检测、企业授权合规重算与审计日志。
/// </summary>
public sealed class SqliteFontRepository : IFontRepository, IDisposable
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public SqliteFontRepository(string databasePath)
    {
        if (databasePath != ":memory:")
        {
            string? dir = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        }.ToString();
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        await pragma.ExecuteNonQueryAsync(ct);
        return conn;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;

                CREATE TABLE IF NOT EXISTS font_sources (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    path TEXT NOT NULL UNIQUE,
                    kind TEXT NOT NULL,
                    recursive INTEGER NOT NULL DEFAULT 1,
                    enabled INTEGER NOT NULL DEFAULT 1,
                    last_scanned_at TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS font_files (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    source_id INTEGER NOT NULL REFERENCES font_sources(id) ON DELETE CASCADE,
                    path TEXT NOT NULL UNIQUE,
                    sha256 TEXT NOT NULL,
                    size INTEGER NOT NULL,
                    mtime_utc TEXT NOT NULL,
                    format INTEGER NOT NULL,
                    face_count INTEGER NOT NULL,
                    status INTEGER NOT NULL,
                    validation_message TEXT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_files_source ON font_files(source_id);
                CREATE INDEX IF NOT EXISTS idx_files_sha256 ON font_files(sha256);

                CREATE TABLE IF NOT EXISTS licenses (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    vendor TEXT NOT NULL,
                    product TEXT NOT NULL,
                    license_no TEXT NOT NULL,
                    seats INTEGER NOT NULL DEFAULT 1,
                    expires_on TEXT NULL,
                    notes TEXT NULL,
                    match_pattern TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS font_faces (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    file_id INTEGER NOT NULL REFERENCES font_files(id) ON DELETE CASCADE,
                    face_index INTEGER NOT NULL,
                    family TEXT NOT NULL,
                    english_family TEXT NOT NULL DEFAULT '',
                    subfamily TEXT NOT NULL,
                    typo_family TEXT NULL,
                    typo_subfamily TEXT NULL,
                    full_name TEXT NOT NULL,
                    postscript TEXT NOT NULL,
                    version TEXT NOT NULL,
                    weight INTEGER NOT NULL,
                    width INTEGER NOT NULL,
                    italic INTEGER NOT NULL,
                    monospace INTEGER NOT NULL,
                    variable INTEGER NOT NULL,
                    color INTEGER NOT NULL,
                    panose TEXT NOT NULL,
                    fs_type INTEGER NOT NULL,
                    vendor_id TEXT NOT NULL,
                    vendor_name TEXT NOT NULL,
                    designer TEXT NOT NULL,
                    copyright TEXT NOT NULL,
                    license_text TEXT NOT NULL,
                    license_url TEXT NOT NULL,
                    sample_text TEXT NOT NULL,
                    glyph_count INTEGER NOT NULL,
                    units_per_em INTEGER NOT NULL,
                    ascender INTEGER NOT NULL,
                    descender INTEGER NOT NULL,
                    category INTEGER NOT NULL,
                    scripts TEXT NOT NULL,
                    features TEXT NOT NULL,
                    variable_axes_json TEXT NOT NULL,
                    gb2312_cov REAL NOT NULL,
                    cjk_cov REAL NOT NULL,
                    latin_cov REAL NOT NULL,
                    base_compliance_risk INTEGER NOT NULL,
                    compliance_risk INTEGER NOT NULL,
                    license_id INTEGER NULL REFERENCES licenses(id) ON DELETE SET NULL,
                    is_favorite INTEGER NOT NULL DEFAULT 0,
                    auto_activate INTEGER NOT NULL DEFAULT 0,
                    rating INTEGER NOT NULL DEFAULT 0,
                    activation_state INTEGER NOT NULL DEFAULT 0,
                    install_scope INTEGER NOT NULL DEFAULT 0,
                    registry_value_name TEXT NULL,
                    indexed_at TEXT NOT NULL,
                    UNIQUE(file_id, face_index)
                );
                CREATE INDEX IF NOT EXISTS idx_faces_family ON font_faces(family);
                CREATE INDEX IF NOT EXISTS idx_faces_category ON font_faces(category);
                CREATE INDEX IF NOT EXISTS idx_faces_activation ON font_faces(activation_state);
                CREATE INDEX IF NOT EXISTS idx_faces_compliance ON font_faces(compliance_risk);
                CREATE INDEX IF NOT EXISTS idx_faces_postscript ON font_faces(postscript);

                CREATE VIRTUAL TABLE IF NOT EXISTS font_fts USING fts5(
                    face_id UNINDEXED,
                    family,
                    subfamily,
                    full_name,
                    postscript,
                    vendor_name,
                    designer,
                    copyright,
                    tokenize = 'trigram'
                );

                CREATE TABLE IF NOT EXISTS collections (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL UNIQUE,
                    kind INTEGER NOT NULL,
                    description TEXT NULL,
                    smart_query_json TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS collection_faces (
                    collection_id INTEGER NOT NULL REFERENCES collections(id) ON DELETE CASCADE,
                    face_id INTEGER NOT NULL REFERENCES font_faces(id) ON DELETE CASCADE,
                    PRIMARY KEY (collection_id, face_id)
                );

                CREATE TABLE IF NOT EXISTS tags (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL UNIQUE,
                    color_hex TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS face_tags (
                    face_id INTEGER NOT NULL REFERENCES font_faces(id) ON DELETE CASCADE,
                    tag_id INTEGER NOT NULL REFERENCES tags(id) ON DELETE CASCADE,
                    PRIMARY KEY (face_id, tag_id)
                );

                CREATE TABLE IF NOT EXISTS audit_logs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    at_utc TEXT NOT NULL,
                    user_name TEXT NOT NULL,
                    machine_name TEXT NOT NULL,
                    action INTEGER NOT NULL,
                    face_id INTEGER NULL,
                    target_name TEXT NOT NULL,
                    detail_json TEXT NOT NULL,
                    prev_hash TEXT NOT NULL DEFAULT '',
                    entry_hash TEXT NOT NULL DEFAULT ''
                );
                CREATE INDEX IF NOT EXISTS idx_audit_at ON audit_logs(at_utc DESC);
                """;
            await cmd.ExecuteNonQueryAsync(ct);

            // Idempotent migrations for existing databases
            string[] migrations =
            [
                "ALTER TABLE font_faces ADD COLUMN auto_activate INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE font_faces ADD COLUMN english_family TEXT NOT NULL DEFAULT '';",
                "ALTER TABLE audit_logs ADD COLUMN prev_hash TEXT NOT NULL DEFAULT '';",
                "ALTER TABLE audit_logs ADD COLUMN entry_hash TEXT NOT NULL DEFAULT '';",
            ];
            foreach (string sql in migrations)
            {
                try
                {
                    await using var mig = conn.CreateCommand();
                    mig.CommandText = sql;
                    await mig.ExecuteNonQueryAsync(ct);
                }
                catch (SqliteException) { /* Column already exists */ }
            }

            await SeedDefaultSmartCollectionsAsync(conn, ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static async Task SeedDefaultSmartCollectionsAsync(SqliteConnection conn, CancellationToken ct)
    {
        var defaults = new (string Name, string Desc, FontQueryFilter Filter)[]
        {
            ("可变字体 (Variable)", "所有包含 fvar 轴的 OpenType 可变字体", new FontQueryFilter { IsVariable = true }),
            ("等宽编程字体 (Monospace)", "所有等宽字体", new FontQueryFilter { IsMonospace = true }),
            ("中文字体 (CJK)", "支持汉字脚本的字体", new FontQueryFilter { Script = "Han" }),
            ("高风险商业字体", "识别为知名商业厂商且未登记企业授权的字体", new FontQueryFilter { ComplianceRisk = ComplianceRisk.High }),
            ("彩色字体 (Color)", "包含 COLR/SVG/sbix/CBDT 的彩色字体", new FontQueryFilter { IsColor = true }),
        };

        foreach (var (name, desc, filter) in defaults)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO collections (name, kind, description, smart_query_json) VALUES ($n, $k, $d, $q)";
            cmd.Parameters.AddWithValue("$n", name);
            cmd.Parameters.AddWithValue("$k", (int)CollectionKind.Smart);
            cmd.Parameters.AddWithValue("$d", desc);
            cmd.Parameters.AddWithValue("$q", JsonSerializer.Serialize(filter));
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    public async Task<IReadOnlyList<FontSource>> GetSourcesAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, path, kind, recursive, enabled, last_scanned_at FROM font_sources ORDER BY id";
        var list = new List<FontSource>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new FontSource(
                r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetInt32(4) != 0, r.GetInt32(5) != 0,
                r.IsDBNull(6) ? null : DateTimeOffset.Parse(r.GetString(6))));
        }
        return list;
    }

    public async Task<long> UpsertSourceAsync(FontSource source, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO font_sources (name, path, kind, recursive, enabled, last_scanned_at)
                VALUES ($name, $path, $kind, $rec, $en, $at)
                ON CONFLICT(path) DO UPDATE SET
                    name = excluded.name,
                    kind = excluded.kind,
                    recursive = excluded.recursive,
                    enabled = excluded.enabled
                RETURNING id;
                """;
            cmd.Parameters.AddWithValue("$name", source.Name);
            cmd.Parameters.AddWithValue("$path", source.Path);
            cmd.Parameters.AddWithValue("$kind", source.Kind);
            cmd.Parameters.AddWithValue("$rec", source.Recursive ? 1 : 0);
            cmd.Parameters.AddWithValue("$en", source.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$at", source.LastScannedAt?.ToString("O") ?? (object)DBNull.Value);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
        }
        finally { _writeLock.Release(); }
    }

    public async Task DeleteSourceAsync(long sourceId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                DELETE FROM font_fts WHERE face_id IN (
                    SELECT ff.id FROM font_faces ff JOIN font_files f ON f.id = ff.file_id WHERE f.source_id = $id
                );
                DELETE FROM font_sources WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", sourceId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task UpdateSourceScannedAsync(long sourceId, DateTimeOffset scannedAt, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE font_sources SET last_scanned_at = $at WHERE id = $id";
            cmd.Parameters.AddWithValue("$at", scannedAt.ToString("O"));
            cmd.Parameters.AddWithValue("$id", sourceId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<FontFileRecord?> GetFileByPathAsync(string path, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, source_id, path, sha256, size, mtime_utc, format, face_count, status, validation_message FROM font_files WHERE path = $p";
        cmd.Parameters.AddWithValue("$p", path);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return ReadFileRow(r);
    }

    public async Task<IReadOnlyList<FontFileRecord>> GetFilesBySourceAsync(long sourceId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, source_id, path, sha256, size, mtime_utc, format, face_count, status, validation_message FROM font_files WHERE source_id = $s";
        cmd.Parameters.AddWithValue("$s", sourceId);
        var list = new List<FontFileRecord>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadFileRow(r));
        return list;
    }

    private static FontFileRecord ReadFileRow(SqliteDataReader r) => new(
        r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetInt64(4),
        DateTimeOffset.Parse(r.GetString(5)), (FontFormat)r.GetInt32(6), r.GetInt32(7),
        (FontFileStatus)r.GetInt32(8), r.IsDBNull(9) ? null : r.GetString(9));

    public async Task<IReadOnlyList<long>> UpsertFileWithFacesAsync(FontFileRecord file, IReadOnlyList<FontFaceRecord> faces, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

            long fileId;
            await using (var fcmd = conn.CreateCommand())
            {
                fcmd.Transaction = tx;
                fcmd.CommandText = """
                    INSERT INTO font_files (source_id, path, sha256, size, mtime_utc, format, face_count, status, validation_message)
                    VALUES ($sid, $path, $sha, $sz, $mt, $fmt, $fc, $st, $msg)
                    ON CONFLICT(path) DO UPDATE SET
                        source_id = excluded.source_id,
                        sha256 = excluded.sha256,
                        size = excluded.size,
                        mtime_utc = excluded.mtime_utc,
                        format = excluded.format,
                        face_count = excluded.face_count,
                        status = excluded.status,
                        validation_message = excluded.validation_message
                    RETURNING id;
                    """;
                fcmd.Parameters.AddWithValue("$sid", file.SourceId);
                fcmd.Parameters.AddWithValue("$path", file.Path);
                fcmd.Parameters.AddWithValue("$sha", file.Sha256);
                fcmd.Parameters.AddWithValue("$sz", file.Size);
                fcmd.Parameters.AddWithValue("$mt", file.LastWriteTimeUtc.ToString("O"));
                fcmd.Parameters.AddWithValue("$fmt", (int)file.Format);
                fcmd.Parameters.AddWithValue("$fc", file.FaceCount);
                fcmd.Parameters.AddWithValue("$st", (int)file.Status);
                fcmd.Parameters.AddWithValue("$msg", (object?)file.ValidationMessage ?? DBNull.Value);
                fileId = Convert.ToInt64(await fcmd.ExecuteScalarAsync(ct));
            }

            var upsertedIds = new List<long>(faces.Count);
            foreach (var face in faces)
            {
                long faceId;
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        INSERT INTO font_faces (
                            file_id, face_index, family, english_family, subfamily, typo_family, typo_subfamily,
                            full_name, postscript, version, weight, width, italic, monospace, variable, color,
                            panose, fs_type, vendor_id, vendor_name, designer, copyright, license_text, license_url, sample_text,
                            glyph_count, units_per_em, ascender, descender, category, scripts, features, variable_axes_json,
                            gb2312_cov, cjk_cov, latin_cov, base_compliance_risk, compliance_risk,
                            activation_state, install_scope, registry_value_name, indexed_at
                        ) VALUES (
                            $fid, $idx, $fam, $efam, $sub, $tfam, $tsub,
                            $full, $ps, $ver, $wt, $wd, $it, $mo, $va, $co,
                            $pan, $fst, $vid, $vname, $des, $copy, $lic, $lurl, $samp,
                            $gc, $upm, $asc, $desc, $cat, $scr, $feat, $axes,
                            $gb, $cjk, $lat, $brisk, $risk,
                            $act, $scope, $reg, $iat
                        )
                        ON CONFLICT(file_id, face_index) DO UPDATE SET
                            family = excluded.family, english_family = excluded.english_family, subfamily = excluded.subfamily,
                            typo_family = excluded.typo_family, typo_subfamily = excluded.typo_subfamily,
                            full_name = excluded.full_name, postscript = excluded.postscript,
                            version = excluded.version, weight = excluded.weight, width = excluded.width,
                            italic = excluded.italic, monospace = excluded.monospace, variable = excluded.variable,
                            color = excluded.color, panose = excluded.panose, fs_type = excluded.fs_type,
                            vendor_id = excluded.vendor_id, vendor_name = excluded.vendor_name,
                            designer = excluded.designer, copyright = excluded.copyright,
                            license_text = excluded.license_text, license_url = excluded.license_url,
                            sample_text = excluded.sample_text, glyph_count = excluded.glyph_count,
                            units_per_em = excluded.units_per_em, ascender = excluded.ascender, descender = excluded.descender,
                            category = excluded.category, scripts = excluded.scripts, features = excluded.features,
                            variable_axes_json = excluded.variable_axes_json,
                            gb2312_cov = excluded.gb2312_cov, cjk_cov = excluded.cjk_cov, latin_cov = excluded.latin_cov,
                            base_compliance_risk = excluded.base_compliance_risk,
                            compliance_risk = CASE WHEN license_id IS NOT NULL THEN 4 ELSE excluded.compliance_risk END,
                            registry_value_name = COALESCE(registry_value_name, excluded.registry_value_name),
                            indexed_at = excluded.indexed_at
                        RETURNING id;
                        """;
                    cmd.Parameters.AddWithValue("$fid", fileId);
                    cmd.Parameters.AddWithValue("$idx", face.FaceIndex);
                    cmd.Parameters.AddWithValue("$fam", face.FamilyName);
                    cmd.Parameters.AddWithValue("$efam", face.EnglishFamilyName);
                    cmd.Parameters.AddWithValue("$sub", face.SubfamilyName);
                    cmd.Parameters.AddWithValue("$tfam", (object?)face.TypographicFamily ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$tsub", (object?)face.TypographicSubfamily ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$full", face.FullName);
                    cmd.Parameters.AddWithValue("$ps", face.PostScriptName);
                    cmd.Parameters.AddWithValue("$ver", face.Version);
                    cmd.Parameters.AddWithValue("$wt", face.Weight);
                    cmd.Parameters.AddWithValue("$wd", face.Width);
                    cmd.Parameters.AddWithValue("$it", face.IsItalic ? 1 : 0);
                    cmd.Parameters.AddWithValue("$mo", face.IsMonospace ? 1 : 0);
                    cmd.Parameters.AddWithValue("$va", face.IsVariable ? 1 : 0);
                    cmd.Parameters.AddWithValue("$co", face.IsColor ? 1 : 0);
                    cmd.Parameters.AddWithValue("$pan", face.Panose);
                    cmd.Parameters.AddWithValue("$fst", face.FsType);
                    cmd.Parameters.AddWithValue("$vid", face.VendorId);
                    cmd.Parameters.AddWithValue("$vname", face.VendorName);
                    cmd.Parameters.AddWithValue("$des", face.Designer);
                    cmd.Parameters.AddWithValue("$copy", face.Copyright);
                    cmd.Parameters.AddWithValue("$lic", face.LicenseText);
                    cmd.Parameters.AddWithValue("$lurl", face.LicenseUrl);
                    cmd.Parameters.AddWithValue("$samp", face.SampleText);
                    cmd.Parameters.AddWithValue("$gc", face.GlyphCount);
                    cmd.Parameters.AddWithValue("$upm", face.UnitsPerEm);
                    cmd.Parameters.AddWithValue("$asc", face.Ascender);
                    cmd.Parameters.AddWithValue("$desc", face.Descender);
                    cmd.Parameters.AddWithValue("$cat", (int)face.Category);
                    cmd.Parameters.AddWithValue("$scr", face.Scripts);
                    cmd.Parameters.AddWithValue("$feat", face.OpenTypeFeatures);
                    cmd.Parameters.AddWithValue("$axes", face.VariableAxesJson);
                    cmd.Parameters.AddWithValue("$gb", face.Gb2312Coverage);
                    cmd.Parameters.AddWithValue("$cjk", face.CjkCoverage);
                    cmd.Parameters.AddWithValue("$lat", face.BasicLatinCoverage);
                    cmd.Parameters.AddWithValue("$brisk", (int)face.ComplianceRisk);
                    cmd.Parameters.AddWithValue("$risk", (int)face.ComplianceRisk);
                    cmd.Parameters.AddWithValue("$act", (int)face.ActivationState);
                    cmd.Parameters.AddWithValue("$scope", (int)face.InstallScope);
                    cmd.Parameters.AddWithValue("$reg", (object?)face.RegistryValueName ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$iat", face.IndexedAt.ToString("O"));
                    faceId = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
                    upsertedIds.Add(faceId);
                }

                await using (var ftsDel = conn.CreateCommand())
                {
                    ftsDel.Transaction = tx;
                    ftsDel.CommandText = "DELETE FROM font_fts WHERE face_id = $id";
                    ftsDel.Parameters.AddWithValue("$id", faceId);
                    await ftsDel.ExecuteNonQueryAsync(ct);
                }

                await using (var ftsIns = conn.CreateCommand())
                {
                    ftsIns.Transaction = tx;
                    ftsIns.CommandText = """
                        INSERT INTO font_fts (face_id, family, subfamily, full_name, postscript, vendor_name, designer, copyright)
                        VALUES ($id, $fam, $sub, $full, $ps, $vn, $des, $copy);
                        """;
                    string ftsFamily = string.IsNullOrWhiteSpace(face.EnglishFamilyName) ||
                                       string.Equals(face.EnglishFamilyName, face.DisplayFamily, StringComparison.OrdinalIgnoreCase)
                        ? face.DisplayFamily
                        : $"{face.DisplayFamily} {face.EnglishFamilyName}";
                    ftsIns.Parameters.AddWithValue("$id", faceId);
                    ftsIns.Parameters.AddWithValue("$fam", ftsFamily);
                    ftsIns.Parameters.AddWithValue("$sub", face.DisplaySubfamily);
                    ftsIns.Parameters.AddWithValue("$full", face.FullName);
                    ftsIns.Parameters.AddWithValue("$ps", face.PostScriptName);
                    ftsIns.Parameters.AddWithValue("$vn", face.VendorName);
                    ftsIns.Parameters.AddWithValue("$des", face.Designer);
                    ftsIns.Parameters.AddWithValue("$copy", face.Copyright);
                    await ftsIns.ExecuteNonQueryAsync(ct);
                }
            }

            await tx.CommitAsync(ct);
            return upsertedIds;
        }
        finally { _writeLock.Release(); }
    }

    public async Task DeleteFileAsync(long fileId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                DELETE FROM font_fts WHERE face_id IN (SELECT id FROM font_faces WHERE file_id = $id);
                DELETE FROM font_files WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", fileId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<FontQueryResult> QueryFacesAsync(FontQueryFilter filter, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);

        // If CollectionId points to a Smart collection, merge its saved filter
        FontQueryFilter eff = filter;
        long? staticCollectionId = null;
        if (filter.CollectionId is { } cid)
        {
            await using var ccmd = conn.CreateCommand();
            ccmd.CommandText = "SELECT kind, smart_query_json FROM collections WHERE id = $cid";
            ccmd.Parameters.AddWithValue("$cid", cid);
            await using var cr = await ccmd.ExecuteReaderAsync(ct);
            if (await cr.ReadAsync(ct))
            {
                var kind = (CollectionKind)cr.GetInt32(0);
                if (kind == CollectionKind.Smart && !cr.IsDBNull(1))
                {
                    var smart = JsonSerializer.Deserialize<FontQueryFilter>(cr.GetString(1));
                    if (smart is not null)
                    {
                        eff = MergeSmartFilter(filter, smart);
                    }
                }
                else
                {
                    staticCollectionId = cid;
                }
            }
        }

        var where = new List<string>();
        var parameters = new List<(string Name, object Value)>();

        if (!string.IsNullOrWhiteSpace(eff.SearchText))
        {
            string q = eff.SearchText.Trim();
            if (q.Length >= 3)
            {
                string escaped = "\"" + q.Replace("\"", "\"\"") + "\"";
                where.Add("ff.id IN (SELECT face_id FROM font_fts WHERE font_fts MATCH $fts)");
                parameters.Add(("$fts", escaped));
            }
            else
            {
                where.Add("(ff.family LIKE $lk OR ff.english_family LIKE $lk OR ff.typo_family LIKE $lk OR ff.full_name LIKE $lk OR ff.postscript LIKE $lk OR ff.vendor_name LIKE $lk OR ff.designer LIKE $lk)");
                parameters.Add(("$lk", $"%{q}%"));
            }
        }

        if (eff.Format is { } fmt) { where.Add("f.format = $fmt"); parameters.Add(("$fmt", (int)fmt)); }
        if (eff.Category is { } cat) { where.Add("ff.category = $cat"); parameters.Add(("$cat", (int)cat)); }
        if (eff.ActivationFilter is { } actMode && actMode != ActivationFilterMode.All)
        {
            switch (actMode)
            {
                case ActivationFilterMode.Available:
                    where.Add("ff.activation_state IN (1, 2, 3)");
                    break;
                case ActivationFilterMode.Installed:
                    where.Add("ff.activation_state IN (2, 3)");
                    break;
                case ActivationFilterMode.SessionActivated:
                    where.Add("ff.activation_state = 1");
                    break;
                case ActivationFilterMode.Inactive:
                    where.Add("ff.activation_state = 0");
                    break;
            }
        }
        else if (eff.ActivationState is { } act)
        {
            where.Add("ff.activation_state = $act");
            parameters.Add(("$act", (int)act));
        }
        if (eff.FileStatus is { } st) { where.Add("f.status = $st"); parameters.Add(("$st", (int)st)); }
        if (eff.ComplianceRisk is { } risk) { where.Add("ff.compliance_risk = $risk"); parameters.Add(("$risk", (int)risk)); }
        if (eff.IsVariable is { } v) { where.Add("ff.variable = $var"); parameters.Add(("$var", v ? 1 : 0)); }
        if (eff.IsMonospace is { } m) { where.Add("ff.monospace = $mono"); parameters.Add(("$mono", m ? 1 : 0)); }
        if (eff.IsColor is { } c) { where.Add("ff.color = $col"); parameters.Add(("$col", c ? 1 : 0)); }
        if (eff.IsFavorite is { } fav) { where.Add("ff.is_favorite = $fav"); parameters.Add(("$fav", fav ? 1 : 0)); }
        if (eff.MinWeight is { } minW) { where.Add("ff.weight >= $minw"); parameters.Add(("$minw", minW)); }
        if (eff.MaxWeight is { } maxW) { where.Add("ff.weight <= $maxw"); parameters.Add(("$maxw", maxW)); }
        if (!string.IsNullOrWhiteSpace(eff.Script)) { where.Add("ff.scripts LIKE $scr"); parameters.Add(("$scr", $"%{eff.Script.Trim()}%")); }
        if (eff.SourceId is { } sid) { where.Add("f.source_id = $sid"); parameters.Add(("$sid", sid)); }
        if (staticCollectionId is { } scid) { where.Add("ff.id IN (SELECT face_id FROM collection_faces WHERE collection_id = $scid)"); parameters.Add(("$scid", scid)); }
        if (eff.TagId is { } tid) { where.Add("ff.id IN (SELECT face_id FROM face_tags WHERE tag_id = $tid)"); parameters.Add(("$tid", tid)); }

        string whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";

        string orderCol = eff.SortBy switch
        {
            "weight" => "ff.weight",
            "glyphs" => "ff.glyph_count",
            "recent" => "ff.indexed_at",
            "coverage" => "ff.gb2312_cov",
            _ => "COALESCE(ff.typo_family, ff.family) COLLATE NOCASE, ff.weight",
        };
        string dir = eff.SortDescending ? "DESC" : "ASC";

        int total;
        await using (var countCmd = conn.CreateCommand())
        {
            countCmd.CommandText = $"SELECT COUNT(*) FROM font_faces ff JOIN font_files f ON f.id = ff.file_id {whereSql}";
            foreach (var (n, val) in parameters) countCmd.Parameters.AddWithValue(n, val);
            total = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct));
        }

        var items = new List<FontFaceRecord>();
        await using (var qcmd = conn.CreateCommand())
        {
            qcmd.CommandText = $"""
                {SelectFaceColumns}
                FROM font_faces ff
                JOIN font_files f ON f.id = ff.file_id
                {whereSql}
                ORDER BY {orderCol} {dir}
                LIMIT $take OFFSET $skip;
                """;
            foreach (var (n, val) in parameters) qcmd.Parameters.AddWithValue(n, val);
            qcmd.Parameters.AddWithValue("$take", Math.Clamp(eff.Take, 1, 5000));
            qcmd.Parameters.AddWithValue("$skip", Math.Max(0, eff.Skip));

            await using var r = await qcmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) items.Add(ReadFaceRow(r));
        }

        return new FontQueryResult(items, total);
    }

    private static FontQueryFilter MergeSmartFilter(FontQueryFilter user, FontQueryFilter smart) => user with
    {
        Format = user.Format ?? smart.Format,
        Category = user.Category ?? smart.Category,
        ActivationState = user.ActivationState ?? smart.ActivationState,
        ActivationFilter = user.ActivationFilter ?? smart.ActivationFilter,
        FileStatus = user.FileStatus ?? smart.FileStatus,
        ComplianceRisk = user.ComplianceRisk ?? smart.ComplianceRisk,
        IsVariable = user.IsVariable ?? smart.IsVariable,
        IsMonospace = user.IsMonospace ?? smart.IsMonospace,
        IsColor = user.IsColor ?? smart.IsColor,
        IsFavorite = user.IsFavorite ?? smart.IsFavorite,
        MinWeight = user.MinWeight ?? smart.MinWeight,
        MaxWeight = user.MaxWeight ?? smart.MaxWeight,
        Script = user.Script ?? smart.Script,
    };

    public async Task<FontFaceRecord?> GetFaceByIdAsync(long faceId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"{SelectFaceColumns} FROM font_faces ff JOIN font_files f ON f.id = ff.file_id WHERE ff.id = $id";
        cmd.Parameters.AddWithValue("$id", faceId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadFaceRow(r) : null;
    }

    public async Task SetFavoriteAsync(long faceId, bool isFavorite, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE font_faces SET is_favorite = $fav WHERE id = $id";
            cmd.Parameters.AddWithValue("$fav", isFavorite ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", faceId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task SetAutoActivateAsync(long faceId, bool autoActivate, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE font_faces SET auto_activate = $aa WHERE id = $id";
            cmd.Parameters.AddWithValue("$aa", autoActivate ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", faceId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<IReadOnlyList<FontFaceRecord>> GetAutoActivateFacesAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"{SelectFaceColumns} FROM font_faces ff JOIN font_files f ON f.id = ff.file_id WHERE ff.auto_activate = 1";
        var list = new List<FontFaceRecord>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadFaceRow(r));
        return list;
    }

    public async Task SetRatingAsync(long faceId, int rating, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE font_faces SET rating = $r WHERE id = $id";
            cmd.Parameters.AddWithValue("$r", Math.Clamp(rating, 0, 5));
            cmd.Parameters.AddWithValue("$id", faceId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task UpdateActivationStateAsync(long faceId, ActivationState state, InstallScope scope, string? registryValueName, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE font_faces SET activation_state = $st, install_scope = $sc, registry_value_name = COALESCE($rn, registry_value_name) WHERE id = $id";
            cmd.Parameters.AddWithValue("$st", (int)state);
            cmd.Parameters.AddWithValue("$sc", (int)scope);
            cmd.Parameters.AddWithValue("$rn", (object?)registryValueName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", faceId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task SyncInstalledStatesAsync(IReadOnlyDictionary<string, (InstallScope Scope, string RegistryName)> installedByPath, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

            // Reset InstalledUser / InstalledMachine back to Inactive (preserve SessionActivated)
            await using (var reset = conn.CreateCommand())
            {
                reset.Transaction = tx;
                reset.CommandText = "UPDATE font_faces SET activation_state = 0, install_scope = 0 WHERE activation_state IN (2, 3)";
                await reset.ExecuteNonQueryAsync(ct);
            }

            foreach (var (path, info) in installedByPath)
            {
                await using var upd = conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = """
                    UPDATE font_faces
                    SET activation_state = $st, install_scope = $sc, registry_value_name = $rn
                    WHERE file_id IN (SELECT id FROM font_files WHERE LOWER(path) = LOWER($p));
                    """;
                upd.Parameters.AddWithValue("$st", info.Scope == InstallScope.AllUsers ? (int)ActivationState.InstalledMachine : (int)ActivationState.InstalledUser);
                upd.Parameters.AddWithValue("$sc", (int)info.Scope);
                upd.Parameters.AddWithValue("$rn", info.RegistryName);
                upd.Parameters.AddWithValue("$p", path);
                await upd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    /// <summary>
    /// 启动时将上次进程残留的会话级临时激活状态重置为未激活，再由持久化自动激活逻辑精确重新注入 GDI。
    /// </summary>
    public async Task ResetSessionActivationsAsync(CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE font_faces SET activation_state = 0 WHERE activation_state = 1;";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<IReadOnlyList<DuplicateGroup>> GetDuplicateGroupsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        var groups = new List<DuplicateGroup>();

        // 1. Exact SHA-256 duplicates across different file paths
        var dupHashes = new List<string>();
        await using (var hcmd = conn.CreateCommand())
        {
            hcmd.CommandText = "SELECT sha256 FROM font_files GROUP BY sha256 HAVING COUNT(*) > 1 LIMIT 100";
            await using var r = await hcmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) dupHashes.Add(r.GetString(0));
        }

        foreach (string hash in dupHashes)
        {
            await using var fcmd = conn.CreateCommand();
            fcmd.CommandText = $"{SelectFaceColumns} FROM font_faces ff JOIN font_files f ON f.id = ff.file_id WHERE f.sha256 = $h AND ff.face_index = 0";
            fcmd.Parameters.AddWithValue("$h", hash);
            var faces = new List<FontFaceRecord>();
            await using var r = await fcmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) faces.Add(ReadFaceRow(r));
            if (faces.Count > 1) groups.Add(new DuplicateGroup("ExactHash", hash[..12], faces));
        }

        // 2. Same PostScript name with different hashes (version/vendor conflict)
        var dupPs = new List<string>();
        await using (var pcmd = conn.CreateCommand())
        {
            pcmd.CommandText = """
                SELECT ff.postscript FROM font_faces ff
                JOIN font_files f ON f.id = ff.file_id
                WHERE ff.postscript <> ''
                GROUP BY ff.postscript
                HAVING COUNT(DISTINCT f.sha256) > 1
                LIMIT 100;
                """;
            await using var r = await pcmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) dupPs.Add(r.GetString(0));
        }

        foreach (string ps in dupPs)
        {
            await using var fcmd = conn.CreateCommand();
            fcmd.CommandText = $"{SelectFaceColumns} FROM font_faces ff JOIN font_files f ON f.id = ff.file_id WHERE ff.postscript = $ps";
            fcmd.Parameters.AddWithValue("$ps", ps);
            var faces = new List<FontFaceRecord>();
            await using var r = await fcmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) faces.Add(ReadFaceRow(r));
            if (faces.Count > 1) groups.Add(new DuplicateGroup("SamePostScript", ps, faces));
        }

        return groups;
    }

    public async Task<IReadOnlyList<FontFaceRecord>> GetCorruptedFacesAsync(CancellationToken ct = default)
    {
        var res = await QueryFacesAsync(new FontQueryFilter { FileStatus = FontFileStatus.Corrupted, Take = 500 }, ct);
        return res.Items;
    }

    public async Task<IReadOnlyList<FontCollection>> GetCollectionsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.id, c.name, c.kind, c.description, c.smart_query_json,
                   (SELECT COUNT(*) FROM collection_faces cf WHERE cf.collection_id = c.id)
            FROM collections c
            ORDER BY c.kind, c.name;
            """;
        var list = new List<FontCollection>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new FontCollection(
                r.GetInt64(0), r.GetString(1), (CollectionKind)r.GetInt32(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                r.GetInt32(5)));
        }
        return list;
    }

    public async Task<long> CreateCollectionAsync(FontCollection collection, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO collections (name, kind, description, smart_query_json)
                VALUES ($n, $k, $d, $q)
                ON CONFLICT(name) DO UPDATE SET description = excluded.description, smart_query_json = excluded.smart_query_json
                RETURNING id;
                """;
            cmd.Parameters.AddWithValue("$n", collection.Name);
            cmd.Parameters.AddWithValue("$k", (int)collection.Kind);
            cmd.Parameters.AddWithValue("$d", (object?)collection.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$q", (object?)collection.SmartQueryJson ?? DBNull.Value);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
        }
        finally { _writeLock.Release(); }
    }

    public async Task DeleteCollectionAsync(long collectionId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM collections WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", collectionId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task AddFaceToCollectionAsync(long collectionId, long faceId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO collection_faces (collection_id, face_id) VALUES ($c, $f)";
            cmd.Parameters.AddWithValue("$c", collectionId);
            cmd.Parameters.AddWithValue("$f", faceId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task RemoveFaceFromCollectionAsync(long collectionId, long faceId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM collection_faces WHERE collection_id = $c AND face_id = $f";
            cmd.Parameters.AddWithValue("$c", collectionId);
            cmd.Parameters.AddWithValue("$f", faceId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<IReadOnlyList<long>> GetFaceIdsInCollectionAsync(long collectionId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT face_id FROM collection_faces WHERE collection_id = $c";
        cmd.Parameters.AddWithValue("$c", collectionId);
        var list = new List<long>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(r.GetInt64(0));
        return list;
    }

    public async Task<IReadOnlyList<FontTag>> GetTagsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, color_hex FROM tags ORDER BY name";
        var list = new List<FontTag>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new FontTag(r.GetInt64(0), r.GetString(1), r.GetString(2)));
        return list;
    }

    public async Task<long> CreateTagAsync(string name, string colorHex, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO tags (name, color_hex) VALUES ($n, $c) ON CONFLICT(name) DO UPDATE SET color_hex = excluded.color_hex RETURNING id";
            cmd.Parameters.AddWithValue("$n", name);
            cmd.Parameters.AddWithValue("$c", colorHex);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
        }
        finally { _writeLock.Release(); }
    }

    public async Task AddTagToFaceAsync(long faceId, long tagId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO face_tags (face_id, tag_id) VALUES ($f, $t)";
            cmd.Parameters.AddWithValue("$f", faceId);
            cmd.Parameters.AddWithValue("$t", tagId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task RemoveTagFromFaceAsync(long faceId, long tagId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM face_tags WHERE face_id = $f AND tag_id = $t";
            cmd.Parameters.AddWithValue("$f", faceId);
            cmd.Parameters.AddWithValue("$t", tagId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<IReadOnlyList<FontTag>> GetTagsForFaceAsync(long faceId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT t.id, t.name, t.color_hex FROM tags t JOIN face_tags ft ON ft.tag_id = t.id WHERE ft.face_id = $f ORDER BY t.name";
        cmd.Parameters.AddWithValue("$f", faceId);
        var list = new List<FontTag>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new FontTag(r.GetInt64(0), r.GetString(1), r.GetString(2)));
        return list;
    }

    public async Task<IReadOnlyList<LicenseRecord>> GetLicensesAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, vendor, product, license_no, seats, expires_on, notes, match_pattern FROM licenses ORDER BY vendor, product";
        var list = new List<LicenseRecord>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new LicenseRecord(
                r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4),
                r.IsDBNull(5) ? null : DateOnly.Parse(r.GetString(5)),
                r.IsDBNull(6) ? null : r.GetString(6),
                r.IsDBNull(7) ? null : r.GetString(7)));
        }
        return list;
    }

    public async Task<long> UpsertLicenseAsync(LicenseRecord license, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            if (license.Id > 0)
            {
                cmd.CommandText = """
                    UPDATE licenses SET vendor=$v, product=$p, license_no=$no, seats=$s, expires_on=$ex, notes=$nt, match_pattern=$mp
                    WHERE id = $id;
                    SELECT $id;
                    """;
                cmd.Parameters.AddWithValue("$id", license.Id);
            }
            else
            {
                cmd.CommandText = """
                    INSERT INTO licenses (vendor, product, license_no, seats, expires_on, notes, match_pattern)
                    VALUES ($v, $p, $no, $s, $ex, $nt, $mp)
                    RETURNING id;
                    """;
            }
            cmd.Parameters.AddWithValue("$v", license.Vendor);
            cmd.Parameters.AddWithValue("$p", license.Product);
            cmd.Parameters.AddWithValue("$no", license.LicenseNumber);
            cmd.Parameters.AddWithValue("$s", license.Seats);
            cmd.Parameters.AddWithValue("$ex", license.ExpiresOn?.ToString("O") ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$nt", (object?)license.Notes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$mp", (object?)license.MatchPattern ?? DBNull.Value);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
        }
        finally { _writeLock.Release(); }
    }

    public async Task DeleteLicenseAsync(long licenseId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM licenses WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", licenseId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task RecomputeComplianceAsync(CancellationToken ct = default)
    {
        var licenses = await GetLicensesAsync(ct);
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

            await using (var reset = conn.CreateCommand())
            {
                reset.Transaction = tx;
                reset.CommandText = "UPDATE font_faces SET license_id = NULL, compliance_risk = base_compliance_risk";
                await reset.ExecuteNonQueryAsync(ct);
            }

            foreach (var lic in licenses)
            {
                if (lic.ExpiresOn is { } exp && exp < DateOnly.FromDateTime(DateTime.Today))
                    continue; // Expired license does not grant compliance

                string pattern = !string.IsNullOrWhiteSpace(lic.MatchPattern) ? lic.MatchPattern.Trim() : lic.Vendor.Trim();
                if (string.IsNullOrWhiteSpace(pattern)) continue;

                await using var upd = conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = """
                    UPDATE font_faces
                    SET license_id = $lid, compliance_risk = 4
                    WHERE vendor_name LIKE $pat OR vendor_id LIKE $pat OR family LIKE $pat OR full_name LIKE $pat;
                    """;
                upd.Parameters.AddWithValue("$lid", lic.Id);
                upd.Parameters.AddWithValue("$pat", $"%{pattern}%");
                await upd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task WriteAuditAsync(AuditLogEntry entry, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

            string prevHash = "";
            await using (var lastCmd = conn.CreateCommand())
            {
                lastCmd.Transaction = tx;
                lastCmd.CommandText = "SELECT entry_hash FROM audit_logs ORDER BY id DESC LIMIT 1;";
                object? scalar = await lastCmd.ExecuteScalarAsync(ct);
                if (scalar is string s && !string.IsNullOrEmpty(s))
                    prevHash = s;
            }

            string atUtcIso = entry.TimestampUtc.ToString("O");
            string entryHash = ComputeAuditEntryHash(
                prevHash, atUtcIso, entry.UserName, entry.MachineName,
                (int)entry.Action, entry.FaceId, entry.TargetName, entry.DetailJson);

            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO audit_logs (at_utc, user_name, machine_name, action, face_id, target_name, detail_json, prev_hash, entry_hash)
                    VALUES ($at, $u, $m, $a, $f, $t, $d, $ph, $eh);
                    """;
                cmd.Parameters.AddWithValue("$at", atUtcIso);
                cmd.Parameters.AddWithValue("$u", entry.UserName);
                cmd.Parameters.AddWithValue("$m", entry.MachineName);
                cmd.Parameters.AddWithValue("$a", (int)entry.Action);
                cmd.Parameters.AddWithValue("$f", (object?)entry.FaceId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$t", entry.TargetName);
                cmd.Parameters.AddWithValue("$d", entry.DetailJson);
                cmd.Parameters.AddWithValue("$ph", prevHash);
                cmd.Parameters.AddWithValue("$eh", entryHash);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<AuditChainVerification> VerifyAuditChainAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, at_utc, user_name, machine_name, action, face_id, target_name, detail_json, prev_hash, entry_hash FROM audit_logs ORDER BY id ASC;";

        int total = 0;
        int verified = 0;
        bool chainStarted = false;
        string expectedPrev = "";

        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            total++;
            long id = r.GetInt64(0);
            string atUtc = r.GetString(1);
            string user = r.GetString(2);
            string machine = r.GetString(3);
            int action = r.GetInt32(4);
            long? faceId = r.IsDBNull(5) ? null : r.GetInt64(5);
            string target = r.GetString(6);
            string detail = r.GetString(7);
            string prevHash = r.IsDBNull(8) ? "" : r.GetString(8);
            string entryHash = r.IsDBNull(9) ? "" : r.GetString(9);

            if (!chainStarted && string.IsNullOrEmpty(entryHash))
            {
                // 旧版迁移前历史记录（无哈希字段），跳过但要求后续链接从空 prev_hash 起步
                continue;
            }

            chainStarted = true;
            if (!string.Equals(prevHash, expectedPrev, StringComparison.Ordinal))
            {
                return new AuditChainVerification(false, total, verified, id, $"记录 #{id} 前驱哈希不匹配（疑似删除或篡改历史日志）。");
            }

            string computed = ComputeAuditEntryHash(prevHash, atUtc, user, machine, action, faceId, target, detail);
            if (!string.Equals(entryHash, computed, StringComparison.Ordinal))
            {
                return new AuditChainVerification(false, total, verified, id, $"记录 #{id} 内容摘要校验失败（日志字段疑似被篡改）。");
            }

            expectedPrev = entryHash;
            verified++;
        }

        string msg = total == 0
            ? "审计日志为空（哈希链就绪）"
            : verified == total
                ? $"完整通过 · 全部 {verified} 条日志 SHA-256 哈希链校验一致"
                : $"完整通过 · {verified}/{total} 条已签名日志哈希链一致（含 {total - verified} 条升级前历史记录）";
        return new AuditChainVerification(true, total, verified, null, msg);
    }

    private static string ComputeAuditEntryHash(
        string prevHash, string atUtcIso, string userName, string machineName,
        int action, long? faceId, string targetName, string detailJson)
    {
        string payload = $"{prevHash}|{atUtcIso}|{userName}|{machineName}|{action}|{faceId?.ToString() ?? ""}|{targetName}|{detailJson}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    public async Task<IReadOnlyList<AuditLogEntry>> GetAuditLogsAsync(int take = 200, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, at_utc, user_name, machine_name, action, face_id, target_name, detail_json FROM audit_logs ORDER BY id DESC LIMIT $t";
        cmd.Parameters.AddWithValue("$t", Math.Clamp(take, 1, 5000));
        var list = new List<AuditLogEntry>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new AuditLogEntry(
                r.GetInt64(0),
                DateTimeOffset.Parse(r.GetString(1)),
                r.GetString(2),
                r.GetString(3),
                (AuditAction)r.GetInt32(4),
                r.IsDBNull(5) ? null : r.GetInt64(5),
                r.GetString(6),
                r.GetString(7)));
        }
        return list;
    }

    public async Task<LibrarySummary> GetSummaryAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM font_faces),
                (SELECT COUNT(*) FROM font_files),
                (SELECT COUNT(*) FROM font_faces WHERE activation_state IN (2, 3)),
                (SELECT COUNT(*) FROM font_faces WHERE activation_state = 1),
                (SELECT COUNT(*) FROM font_files WHERE status = 2),
                (SELECT COUNT(*) FROM font_faces WHERE compliance_risk = 3),
                (SELECT COUNT(*) FROM font_faces WHERE variable = 1);
            """;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new LibrarySummary(
            r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3),
            r.GetInt32(4), r.GetInt32(5), r.GetInt32(6));
    }

    private const string SelectFaceColumns = """
        SELECT
            ff.id, ff.file_id, ff.face_index, f.path, f.sha256, f.size, f.format, f.status, f.validation_message,
            ff.family, ff.subfamily, ff.typo_family, ff.typo_subfamily, ff.full_name, ff.postscript, ff.version,
            ff.weight, ff.width, ff.italic, ff.monospace, ff.variable, ff.color,
            ff.panose, ff.fs_type, ff.vendor_id, ff.vendor_name, ff.designer, ff.copyright,
            ff.license_text, ff.license_url, ff.sample_text,
            ff.glyph_count, ff.units_per_em, ff.ascender, ff.descender,
            ff.category, ff.scripts, ff.features, ff.variable_axes_json,
            ff.gb2312_cov, ff.cjk_cov, ff.latin_cov, ff.compliance_risk, ff.license_id,
            ff.is_favorite, ff.rating, ff.activation_state, ff.install_scope, ff.registry_value_name, ff.indexed_at, ff.auto_activate, ff.english_family
        """;

    private static FontFaceRecord ReadFaceRow(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        FileId = r.GetInt64(1),
        FaceIndex = r.GetInt32(2),
        FilePath = r.GetString(3),
        Sha256 = r.GetString(4),
        FileSize = r.GetInt64(5),
        Format = (FontFormat)r.GetInt32(6),
        FileStatus = (FontFileStatus)r.GetInt32(7),
        ValidationMessage = r.IsDBNull(8) ? null : r.GetString(8),
        FamilyName = r.GetString(9),
        SubfamilyName = r.GetString(10),
        TypographicFamily = r.IsDBNull(11) ? null : r.GetString(11),
        TypographicSubfamily = r.IsDBNull(12) ? null : r.GetString(12),
        FullName = r.GetString(13),
        PostScriptName = r.GetString(14),
        Version = r.GetString(15),
        Weight = r.GetInt32(16),
        Width = r.GetInt32(17),
        IsItalic = r.GetInt32(18) != 0,
        IsMonospace = r.GetInt32(19) != 0,
        IsVariable = r.GetInt32(20) != 0,
        IsColor = r.GetInt32(21) != 0,
        Panose = r.GetString(22),
        FsType = (ushort)r.GetInt32(23),
        VendorId = r.GetString(24),
        VendorName = r.GetString(25),
        Designer = r.GetString(26),
        Copyright = r.GetString(27),
        LicenseText = r.GetString(28),
        LicenseUrl = r.GetString(29),
        SampleText = r.GetString(30),
        GlyphCount = r.GetInt32(31),
        UnitsPerEm = r.GetInt32(32),
        Ascender = (short)r.GetInt32(33),
        Descender = (short)r.GetInt32(34),
        Category = (FontCategory)r.GetInt32(35),
        Scripts = r.GetString(36),
        OpenTypeFeatures = r.GetString(37),
        VariableAxesJson = r.GetString(38),
        Gb2312Coverage = r.GetDouble(39),
        CjkCoverage = r.GetDouble(40),
        BasicLatinCoverage = r.GetDouble(41),
        ComplianceRisk = (ComplianceRisk)r.GetInt32(42),
        LicenseId = r.IsDBNull(43) ? null : r.GetInt64(43),
        IsFavorite = r.GetInt32(44) != 0,
        Rating = r.GetInt32(45),
        ActivationState = (ActivationState)r.GetInt32(46),
        InstallScope = (InstallScope)r.GetInt32(47),
        RegistryValueName = r.IsDBNull(48) ? null : r.GetString(48),
        IndexedAt = DateTimeOffset.Parse(r.GetString(49)),
        AutoActivate = r.GetInt32(50) != 0,
        EnglishFamilyName = r.IsDBNull(51) ? "" : r.GetString(51),
    };

    public void Dispose() => _writeLock.Dispose();
}

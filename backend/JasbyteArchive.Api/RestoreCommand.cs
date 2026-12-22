using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Microsoft.Data.Sqlite;

namespace JasbyteArchive.Api;

internal static class RestoreCommand
{
    internal static int Run(string[] args) => Run(args, Environment.GetEnvironmentVariable("ARCHIVE_DATA_DIR"),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static int Run(string[] args, string? configured, string profile)
    {
        if (args is not ["restore", "--snapshot", var raw, "--destination", var destination] ||
            !Guid.TryParseExact(raw, "D", out var id) || id == Guid.Empty)
        {
            Console.Error.WriteLine("restore --snapshot <uuid> --destination <새 절대 경로>");
            return 2;
        }
        try
        {
            var source = new ArchiveSettings(ArchiveSettings.DataPath(configured, profile));
            var result = Backups.Restore(source, id, destination);
            Console.WriteLine($"복원 검증 완료 · 문서 {result.Documents}개 · 휴지통 {result.Trash}개 · 전체 파일 {result.Files.Length}개");
            Console.WriteLine("기존 데이터 위치는 유지됩니다. 새 폴더의 본문, 이미지와 게시 이력을 확인하세요.");
            return 0;
        }
        catch (Exception error) when (error is ArchiveError or IOException or UnauthorizedAccessException
            or ArgumentException or FormatException or SqliteException or JsonException or NotSupportedException)
        {
            Console.Error.WriteLine("복원하지 못했습니다. 백업의 무결성, 폴더 권한과 새 대상 경로를 확인하세요.");
            return 1;
        }
    }
}

using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Microsoft.Data.Sqlite;

namespace JasbyteArchive.Api;

internal static class RestoreCommand
{
    internal static int Run(string[] args)
    {
        if (args is not ["restore", "--snapshot", var raw, "--destination", var destination] ||
            !Guid.TryParseExact(raw, "D", out var id) || id == Guid.Empty)
        {
            Console.Error.WriteLine("restore --snapshot <uuid> --destination <새 절대 경로>");
            return 2;
        }
        try
        {
            var source = new ArchiveSettings(Environment.GetEnvironmentVariable("ARCHIVE_DATA_DIR"));
            Backups.Restore(source, id, destination);
            Console.WriteLine("파일 수, 해시, 문서 ID와 색인을 검증하고 새 폴더에 복원했습니다.");
            return 0;
        }
        catch (Exception error) when (error is ArchiveError or IOException or UnauthorizedAccessException
            or ArgumentException or SqliteException or JsonException or NotSupportedException)
        {
            Console.Error.WriteLine("복원하지 못했습니다. 백업의 무결성, 폴더 권한과 새 대상 경로를 확인하세요.");
            return 1;
        }
    }
}

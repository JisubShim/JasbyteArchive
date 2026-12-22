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
        var rescue = args is ["rescue-notes", "--destination", _];
        Guid id = default;
        if (!rescue && (args is not ["restore", "--snapshot", var raw, "--destination", _] ||
            !Guid.TryParseExact(raw, "D", out id) || id == Guid.Empty))
        {
            Console.Error.WriteLine("restore --snapshot <uuid> --destination <새 절대 경로>");
            Console.Error.WriteLine("rescue-notes --destination <새 절대 경로>");
            return 2;
        }
        try
        {
            var source = new ArchiveSettings(ArchiveSettings.DataPath(configured, profile));
            var destination = args[^1];
            if (rescue)
            {
                var counts = Backups.RescueNotes(source, destination);
                Console.WriteLine($"노트만 보존됨 · 문서 {counts.Notes}개 · 휴지통 {counts.Trash}개 · PNG {counts.Images}개");
                Console.WriteLine("전체 백업이 아닙니다. 글감, 원고, 원고 이미지, 게시 이력, 폴더·즐겨찾기·문서 관계는 제외했습니다. 원본을 보관하세요.");
                return 0;
            }
            var result = Backups.Restore(source, id, destination);
            Console.WriteLine($"복원 검증 완료 · 문서 {result.Documents}개 · 휴지통 {result.Trash}개 · 전체 파일 {result.Files.Length}개");
            Console.WriteLine(result.Files.Any(f => f.Path == OrganizationRepository.Relative)
                    ? "폴더·즐겨찾기·문서 관계를 포함했습니다." : "폴더·즐겨찾기·문서 관계가 없는 사본입니다.");
                Console.WriteLine("기존 데이터 위치는 유지됩니다. 새 폴더의 본문, 이미지와 게시 이력을 확인하세요.");
            return 0;
        }
        catch (Exception error) when (error is ArchiveError or IOException or UnauthorizedAccessException
            or ArgumentException or FormatException or SqliteException or JsonException or NotSupportedException)
        {
            if (error is ArchiveError reason) Console.Error.WriteLine(reason.Code);
            Console.Error.WriteLine(rescue ? "보존 실패 · 노트와 이미지, 접근 권한과 새 대상 경로를 확인하세요."
                : "복원하지 못했습니다. 백업의 무결성, 폴더 권한과 새 대상 경로를 확인하세요.");
            return 1;
        }
    }
}

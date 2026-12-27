using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Security;

public static class RolePermissions
{
    public static bool Allows(UserRole role, Permission permission) => Enum.IsDefined(permission) && role switch
    {
        UserRole.Administrator => true,
        UserRole.Editor => permission is Permission.Read or Permission.EditLedger or Permission.EditDraftMap
            or Permission.ExportMemorialCsv or Permission.ExportVisitorGuide or Permission.ExportLedgerPdf,
        UserRole.Viewer => permission == Permission.Read,
        _ => false
    };
}

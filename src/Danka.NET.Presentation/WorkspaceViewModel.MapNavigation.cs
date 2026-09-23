using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Presentation.Burial;
using Danka.NET.Presentation.Maps;

namespace Danka.NET.Presentation;

public sealed partial class WorkspaceViewModel
{
    private async Task<bool> OpenMapBurialSpaceAsync(Guid shapeId, Guid burialSpaceId, CancellationToken cancellationToken)
    {
        if (ActiveEditor is not MapEditor map || map.SelectedShape?.Value is not { } shape
            || shape.ShapeId != shapeId || shape.BurialSpaceId != burialSpaceId || map.SelectedSite is not { } mapSite)
            return false;
        var tab = Tabs.FirstOrDefault(value => value.Editor is BurialEditor);
        if (tab?.Editor is not BurialEditor burial) return false;

        var accepted = false;
        await RunAsync(async token =>
        {
            var lease = _session.Capture(Permission.Read);
            var prepared = await _application.SendAsync(new GetBurialSpace(burialSpaceId), token);
            var sites = await _application.SendAsync(new GetBurialSites(), token);
            _session.EnsureCurrent(lease);
            if (prepared is null || prepared.IsDeleted || prepared.Input.BurialSiteId != mapSite.Id
                || !sites.Any(value => value.Id == mapSite.Id))
                throw new UseCaseException("MAP_TARGET_CHANGED", "地図に紐付く区画が変更されています。地図を更新してください。");
            if (!ReferenceEquals(ActiveEditor, map) || map.SelectedShape?.Value is not { } selected
                || selected.ShapeId != shapeId || selected.BurialSpaceId != burialSpaceId || map.SelectedSite?.Id != mapSite.Id) return;
            try
            {
                await burial.ActivateAsync();
                await burial.RefreshAsync(token);
                var site = burial.Sites.FirstOrDefault(value => value.Id == mapSite.Id)
                    ?? throw new UseCaseException("MAP_TARGET_CHANGED", "区画の施設が変更されています。地図を更新してください。");
                if (!await burial.SelectSiteAsync(site, token)
                    || !await burial.SelectSpaceAsync(prepared, token, refreshIfSelected: true, useProvidedDetails: true)) return;
                _session.EnsureCurrent(lease);
                if (!ReferenceEquals(ActiveEditor, map) || map.SelectedShape?.Value is not { } ready
                    || ready.ShapeId != shapeId || ready.BurialSpaceId != burialSpaceId || map.SelectedSite?.Id != mapSite.Id) return;
                if (!await ResolveUnsavedAsync(token)) return;
                _session.EnsureCurrent(lease);
                if (!ReferenceEquals(ActiveEditor, map)) return;
                var current = await _application.SendAsync(new GetBurialSpace(burialSpaceId), token);
                _session.EnsureCurrent(lease);
                if (current is null || current.IsDeleted || current.Input.BurialSiteId != mapSite.Id
                    || current.Revision != prepared.Revision)
                    throw new UseCaseException("MAP_TARGET_CHANGED", "地図に紐付く区画が変更されています。地図を更新してください。");
                await map.DeactivateAsync();
                _session.EnsureCurrent(lease);
                SelectedTab = tab;
                accepted = true;
            }
            catch
            {
                if (!map.IsActive && _session.Current?.UserId == lease.User.UserId) await map.ActivateAsync();
                throw;
            }
            finally
            {
                if (!accepted && burial.IsActive) await burial.DeactivateAsync();
            }
        }, cancellationToken);
        return accepted;
    }
}

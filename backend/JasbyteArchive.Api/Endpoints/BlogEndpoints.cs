using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;
using Microsoft.AspNetCore.Http.Features;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints
{
    private enum BlogAction { Candidates, Select, List, Create, Detail, Update, Image, Upload, Preview, Review }
    private readonly DraftReview reviews = new(TimeProvider.System);
    private sealed record PreviewInput(string Channel);
    private sealed record Selection(bool Selected);
    private sealed record NewDraft(Guid Id, SourceRef[] Sources);

    private void MapBlog(RouteGroupBuilder group)
    {
        Func<HttpContext, Task<IResult>> Handle(BlogAction action) => ctx => HandleAsync(ctx, Operation.Blog, action);
        group.MapGet("/candidates", Handle(BlogAction.Candidates));
        group.MapPut("/candidates/{id}", Handle(BlogAction.Select));
        group.MapGet("/drafts", Handle(BlogAction.List));
        group.MapPost("/drafts", Handle(BlogAction.Create));
        group.MapGet("/drafts/{id}", Handle(BlogAction.Detail));
        group.MapPut("/drafts/{id}", Handle(BlogAction.Update));
        group.MapPost("/drafts/{id}/preview", Handle(BlogAction.Preview));
        group.MapPost("/drafts/{id}/review", Handle(BlogAction.Review));
        group.MapGet("/drafts/{id}/images/{imageId}", Handle(BlogAction.Image));
        group.MapPut("/drafts/{id}/images/{imageId}", Handle(BlogAction.Upload));
    }

    private async Task<Func<BlogService, object>> ReadBlog(HttpContext ctx, BlogAction action, Guid id, CancellationToken token)
    {
        var request = ctx.Request;
        var imageId = request.RouteValues["imageId"] is string raw ? Fields.Id(raw) : Guid.Empty;
        if (HttpMethods.IsGet(request.Method))
        {
            if (ctx.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true) throw ArchiveError.Invalid();
            return action switch
            {
                BlogAction.Candidates => service => service.Candidates(),
                BlogAction.List => service => service.List(),
                BlogAction.Image => service => service.Image(id, imageId),
                BlogAction.Detail => service => service.Detail(service.Current(id)),
                _ => throw ArchiveError.Invalid()
            };
        }

        var revision = action == BlogAction.Create ? "" : ArchiveInput.Revision(request);
        if (action == BlogAction.Upload)
        {
            var bytes = await ReadImage(request, token);
            return service => service.Upload(id, revision, imageId, bytes, token);
        }
        if (!request.HasJsonContentType()) throw ArchiveError.Invalid();
        const int max = 4 * 1024 * 1024;
        if (request.ContentLength > max) throw ArchiveError.Large();
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limits)
            limits.MaxRequestBodySize = max;
        async Task<T> Parse<T>() where T : class =>
            await JsonSerializer.DeserializeAsync<T>(request.Body, DraftInput.Strict, token) ?? throw ArchiveError.Invalid();

        switch (action)
        {
            case BlogAction.Select:
                var selection = await Parse<Selection>();
                return service => service.Select(id, selection.Selected, revision, token);
            case BlogAction.Create:
                var create = await Parse<NewDraft>();
                return service => service.Create(create.Id, create.Sources, token);
            case BlogAction.Preview:
                var preview = await Parse<PreviewInput>();
                return service => reviews.Preview(service, id, revision, preview.Channel, request.Cookies[CookieName]!);
            case BlogAction.Review:
                var confirm = await Parse<ConfirmReview>();
                return service => reviews.Complete(service, id, revision, confirm, request.Cookies[CookieName]!);
            case BlogAction.Update:
                var input = await Parse<DraftInput>();
                return service => service.Update(id, input, revision, token);
            default: throw ArchiveError.Invalid();
        }
    }
}

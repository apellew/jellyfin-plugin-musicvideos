using System.IO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.MusicVideos.Organise;

/// <summary>
/// Serves the last organise plan to the plugin's settings page. Administrators only.
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("MusicVideoMetadata")]
public class OrganiseController : ControllerBase
{
    private readonly Organiser _organiser;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrganiseController"/> class.
    /// </summary>
    /// <param name="organiser">The organiser.</param>
    public OrganiseController(Organiser organiser) => _organiser = organiser;

    /// <summary>Gets the last plan.</summary>
    /// <returns>The plan, or 404 if the task hasn't run.</returns>
    [HttpGet("OrganisePlan")]
    public ActionResult GetPlan()
    {
        return System.IO.File.Exists(_organiser.PlanPath)
            ? PhysicalFile(Path.GetFullPath(_organiser.PlanPath), "application/json")
            : NotFound();
    }
}

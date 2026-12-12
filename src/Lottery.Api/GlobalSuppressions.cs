// This file is used by Code Analysis to maintain SuppressMessage
// attributes that are applied to this project.
// Project-level suppressions either have no target or are given
// a specific target and scoped to a namespace, type, member, etc.

using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage("Usage", "ASP0018:Unused route parameter", Justification = "Deeply bound to parameter object", Scope = "member", Target = "~M:Lottery.Api.Controllers.GameController.GetGame(Lottery.Api.Models.Game.Get.GetGameRequest)~System.Threading.Tasks.Task{Microsoft.AspNetCore.Mvc.ActionResult{Lottery.Api.Models.Game.Get.GetGameResponse}}")]
[assembly: SuppressMessage("Usage", "ASP0018:Unused route parameter", Justification = "Deeply bound to parameter object", Scope = "member", Target = "~M:Lottery.Api.Controllers.GameController.EditGame(Lottery.Api.Models.Game.Edit.EditGameRequest)~System.Threading.Tasks.Task{Microsoft.AspNetCore.Mvc.ActionResult{Lottery.Api.Models.Game.Edit.EditGameResponse}}")]
[assembly: SuppressMessage("Usage", "ASP0018:Unused route parameter", Justification = "Deeply bound to parameter object", Scope = "member", Target = "~M:Lottery.Api.Controllers.GameController.ResultGame(Lottery.Api.Models.Game.Result.ResultGameRequest)~System.Threading.Tasks.Task{Microsoft.AspNetCore.Mvc.ActionResult{Lottery.Api.Models.Game.Result.ResultGameResponse}}")]
[assembly: SuppressMessage("Usage", "ASP0018:Unused route parameter", Justification = "Deeply bound to parameter object", Scope = "member", Target = "~M:Lottery.Api.Controllers.EntryController.EditEntry(Lottery.Api.Models.Entry.Edit.EditEntryRequest)~System.Threading.Tasks.Task{Microsoft.AspNetCore.Mvc.ActionResult{Lottery.Api.Models.Entry.Edit.EditEntryResponse}}")]

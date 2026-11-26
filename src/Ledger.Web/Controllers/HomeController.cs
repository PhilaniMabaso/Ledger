using System.Diagnostics;
using Ledger.Web.Models;
using Ledger.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Ledger.Web.Controllers;

public class HomeController(LedgerApiClient ledgerApi) : Controller
{
    private const int RecentAdjustments = 10;
    private const int CustomerIdMaxLength = 50;

    [HttpGet]
    public async Task<IActionResult> Index(string? customerId, CancellationToken ct)
    {
        customerId = customerId?.Trim();
        if (string.IsNullOrEmpty(customerId))
            return View(new CustomerLedgerViewModel());

        if (customerId.Length > CustomerIdMaxLength)
            return View(new CustomerLedgerViewModel
            {
                CustomerId = customerId,
                Error = $"Customer ID must be at most {CustomerIdMaxLength} characters.",
            });

        var lookup = await ledgerApi.LookupAsync(customerId, RecentAdjustments, ct);
        return View(new CustomerLedgerViewModel
        {
            CustomerId = customerId,
            Balance = lookup.Balance,
            Recent = lookup.Recent,
            Error = lookup.Error,
        });
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}

namespace Aero.E2E.Tests.Support;

public static class BlazorExtensions
{
    /// <summary>
    /// Waits until the page is interactive: Blazor Server has connected the SignalR circuit and replaced the prerendered HTML.
    /// Clicks and typing before that are lost silently, so call this after every <c>GotoAsync</c> of an interactive page
    /// (the login page too: the circuit redraws its inputs).
    /// </summary>
    public static async Task WaitForBlazorAsync(this IPage page) =>
        await page.WaitForFunctionAsync("""
            () => {
                // A page without Blazor is ready as soon as it has loaded.
                if (!window.Blazor) return true;
                // Prerendered interactive components are wrapped in <!--Blazor:{...}--> comments until the circuit takes them over.
                const walker = document.createTreeWalker(document, NodeFilter.SHOW_COMMENT);
                while (walker.nextNode()) {
                    if (walker.currentNode.nodeValue.startsWith('Blazor:')) return false;
                }
                return true;
            }
            """);
}

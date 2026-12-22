using KleeneStar.Core.WebRestApi;
using KleeneStar.Model.Entities;
using WebExpress.WebCore.WebAttribute;

namespace KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_
{
    /// <summary>
    /// The prompt of the WQL search over the jobs of the automation: the fields of a job and the
    /// searches the reader ran before.
    /// </summary>
    [Cache]
    public sealed class JobWql : KleeneStarRestApiWqlPrompt<AutomationJob>
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public JobWql()
        {
        }
    }
}

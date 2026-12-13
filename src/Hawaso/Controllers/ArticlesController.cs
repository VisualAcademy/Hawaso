using Microsoft.AspNetCore.Mvc;

namespace Hawaso.Controllers
{
    public class ArticlesController : Controller
    {
        public IActionResult Index() => View();
    }
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TestProject.Models;
using TestProject.Services;

namespace TestProject.Filters {
    public sealed class FileBrowserExceptionFilter : IExceptionFilter {
        public void OnException(ExceptionContext context) {
            if (context.Exception is not FileBrowserException ex)
                return;

            context.Result = new ObjectResult(new ErrorResponse(ex.Message)) {
                StatusCode = ex.StatusCode
            };
            context.ExceptionHandled = true;
        }
    }
}

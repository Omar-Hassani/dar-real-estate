using FluentValidation;
using Microsoft.AspNetCore.Mvc.Filters;
using RealEstate.Application.Common.Exceptions;
using ValidationException = RealEstate.Application.Common.Exceptions.ValidationException;

namespace RealEstate.API.Filters;

/// <summary>
/// Runs the FluentValidation validator registered for each action argument (body or query object) before the action.
/// Failures become a 400 ApiResponse through the GlobalExceptionHandler. Messages are localized by FluentValidation
/// (built-in Arabic/English) and field names come from the resource file ("Field.Price" ...).
/// </summary>
public sealed class FluentValidationFilter(IServiceProvider services) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var failures = new List<ValidationFailure>();

        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null) continue;

            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            if (services.GetService(validatorType) is not IValidator validator) continue;

            var result = await validator.ValidateAsync(new ValidationContext<object>(argument), context.HttpContext.RequestAborted);
            failures.AddRange(result.Errors.Select(e => new ValidationFailure(e.PropertyName, e.ErrorMessage)));
        }

        if (failures.Count > 0) throw new ValidationException(failures);
        await next();
    }
}

using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace InsulinBridge.Blazor.Services;

public sealed class TabulatorInterop(IJSRuntime js)
{
    public Task InitOrReplaceAsync(string elementId , object rows , string lang , object dotNetRef) => js.InvokeVoidAsync("ibTabulator.initOrReplace" , elementId , rows , lang , dotNetRef).AsTask();
    public Task SetFilterAsync(string elementId , string recordType , string searchText) => js.InvokeVoidAsync("ibTabulator.setFilter" , elementId , recordType , searchText).AsTask();
    public Task DestroyAsync(string elementId) => js.InvokeVoidAsync("ibTabulator.destroy" , elementId).AsTask();
    public Task<string> CommitAndBlurDatetimeAsync(ElementReference inputRef)
    => js.InvokeAsync<string>("ibDatetime.commitAndBlur" , inputRef).AsTask();
    public Task OpenPickerAsync(ElementReference inputRef)
    => js.InvokeVoidAsync("ibDatetime.openPicker" , inputRef).AsTask();
}

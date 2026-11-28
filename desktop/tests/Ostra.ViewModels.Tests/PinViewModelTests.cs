using Ostra.Core;
using Ostra.ViewModels;

namespace Ostra.ViewModels.Tests;

public class PinViewModelTests
{
    [Fact]
    public void Starts_locked_when_a_pin_is_set_and_opens_only_with_it()
    {
        using Books books = Books.OpenInMemory();
        books.Pin.Set(string.Empty, "4821");
        var vm = new MainViewModel(books);
        Assert.True(vm.IsLocked);

        vm.UnlockPin = "0000";
        vm.UnlockCommand.Execute(null);
        Assert.True(vm.IsLocked);
        Assert.True(vm.IsPinWrong);
        Assert.Equal(string.Empty, vm.UnlockPin);

        vm.UnlockPin = "4821";
        vm.UnlockCommand.Execute(null);
        Assert.False(vm.IsLocked);

        vm.Palette.Open();
        vm.LockCommand.Execute(null);
        Assert.True(vm.IsLocked);
        Assert.False(vm.Palette.IsOpen);
        Assert.False(vm.IsPinWrong);
    }

    [Fact]
    public void The_page_turns_the_lock_on_and_off()
    {
        using Books books = Books.OpenInMemory();
        var vm = new MainViewModel(books);
        Assert.False(vm.IsLocked);
        Assert.False(vm.HasPin);

        vm.PinPage.NewPin = "4821";
        vm.PinPage.RepeatPin = "4822";
        vm.PinPage.SaveCommand.Execute(null);
        Assert.True(vm.PinPage.StatusIsError);
        Assert.False(books.Pin.IsSet);

        vm.PinPage.RepeatPin = "4821";
        vm.PinPage.SaveCommand.Execute(null);
        Assert.True(vm.HasPin);
        Assert.True(vm.PinPage.HasPin);
        Assert.Equal(string.Empty, vm.PinPage.NewPin);

        vm.PinPage.CurrentPin = "4821";
        vm.PinPage.RemoveCommand.Execute(null);
        Assert.False(vm.HasPin);
        vm.LockCommand.Execute(null);
        Assert.False(vm.IsLocked);
    }
}

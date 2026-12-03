using Ostra.Core;
using Ostra.Core.Data;

namespace Ostra.ViewModels.Tests;

public class LockViewModelTests
{
    private readonly FixedClock _clock = new(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void Wrong_PINs_make_the_next_try_wait()
    {
        using Books books = Books.OpenInMemory(_clock);
        books.Pin.Set(string.Empty, "1234");
        var vm = new MainViewModel(books);

        void Try(string pin)
        {
            vm.UnlockPin = pin;
            vm.UnlockCommand.Execute(null);
        }

        Try("0000");
        Try("0000");
        Try("0000");
        Assert.Equal("Wrong PIN. Try again in 5 seconds.", vm.PinMessage);
        Try("1234");
        Assert.True(vm.IsLocked);
        _clock.UtcNow = _clock.UtcNow.AddSeconds(5);
        Try("1234");
        Assert.False(vm.IsLocked);
    }

    [Fact]
    public void Idle_lock_is_off_until_chosen()
    {
        using Books books = Books.OpenInMemory(_clock);
        books.Pin.Set(string.Empty, "1234");
        var vm = new MainViewModel(books);
        vm.UnlockPin = "1234";
        vm.UnlockCommand.Execute(null);

        _clock.UtcNow = _clock.UtcNow.AddHours(5);
        vm.LockIfIdle();
        Assert.False(vm.IsLocked);

        vm.PinPage.Idle = vm.PinPage.IdleChoices[2];
        vm.Touch();
        _clock.UtcNow = _clock.UtcNow.AddMinutes(4);
        vm.LockIfIdle();
        Assert.False(vm.IsLocked);
        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        vm.LockIfIdle();
        Assert.True(vm.IsLocked);
    }
}

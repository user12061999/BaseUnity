using System;
using System.Threading;
using System.Threading.Tasks;
using BaseUnity.Popups;
using NUnit.Framework;

namespace BaseUnity.ModuleTests.Popups
{
    public sealed class PopupQueueTests
    {
        private static PopupContent Text(string title) => new PopupContent { title = title, message = "m" };

        [Test] public void WithoutPresenterRequestsAreUnavailable()
        {
            var queue = new PopupQueue();
            var result = queue.Enqueue("a", Text("A"));
            Assert.IsTrue(result.IsCompleted);
            Assert.AreEqual(PopupResult.Unavailable, result.Result);
        }

        [Test] public async Task PriorityOrdersWaitingEntriesWithoutPreempting()
        {
            var queue = new PopupQueue();
            using (queue.AttachPresenter())
            {
                var low = queue.Enqueue("low", Text("low"), 0);
                var mid = queue.Enqueue("mid", Text("mid"), 1);
                var high = queue.Enqueue("high", Text("high"), 5);
                Assert.AreEqual("low", queue.Active.Id, "first popup stays on screen");
                queue.Resolve("low", true);
                Assert.AreEqual("high", queue.Active.Id);
                queue.Resolve("high", false);
                Assert.AreEqual("mid", queue.Active.Id);
                queue.Resolve("mid", true);
                Assert.AreEqual(PopupResult.Accepted, await low);
                Assert.AreEqual(PopupResult.Dismissed, await high);
                Assert.AreEqual(PopupResult.Accepted, await mid);
                Assert.IsNull(queue.Active);
            }
        }

        [Test] public void SameIdIsDeduplicated()
        {
            var queue = new PopupQueue();
            using (queue.AttachPresenter())
            {
                var first = queue.Enqueue("reward", Text("1"));
                var second = queue.Enqueue("reward", Text("2"));
                Assert.AreSame(first, second);
                Assert.AreEqual("1", queue.Active.Content.title);
            }
        }

        [Test] public void SuspensionHoldsPopupsUntilReleased()
        {
            var queue = new PopupQueue();
            using (queue.AttachPresenter())
            {
                var hold = queue.Suspend();
                queue.Enqueue("a", Text("A"));
                Assert.IsNull(queue.Active);
                Assert.IsFalse(queue.Resolve("a", true));
                hold.Dispose();
                Assert.AreEqual("a", queue.Active.Id);
            }
        }

        [Test] public async Task ScopeCancellationAndPresenterLossCancelEntries()
        {
            var queue = new PopupQueue();
            var presenter = queue.AttachPresenter();
            var ingame = queue.Enqueue("pause", Text("P"), scope: "ingame");
            var home = queue.Enqueue("rate", Text("R"), scope: "home");
            queue.CancelScope("ingame");
            Assert.AreEqual(PopupResult.Cancelled, await ingame);
            Assert.AreEqual("rate", queue.Active.Id);
            presenter.Dispose();
            Assert.AreEqual(PopupResult.Cancelled, await home);
        }

        [Test] public async Task TokenCancellationAndCapacity()
        {
            var queue = new PopupQueue(capacity: 2);
            using (queue.AttachPresenter())
            using (var cts = new CancellationTokenSource())
            {
                var a = queue.Enqueue("a", Text("A"), cancellation: cts.Token);
                queue.Enqueue("b", Text("B"));
                Assert.AreEqual(PopupResult.Unavailable, await queue.Enqueue("c", Text("C")));
                cts.Cancel();
                Assert.AreEqual(PopupResult.Cancelled, await a);
                Assert.AreEqual("b", queue.Active.Id);
            }
        }

        [Test] public void ContentIsCopied()
        {
            var queue = new PopupQueue();
            using (queue.AttachPresenter())
            {
                var content = Text("before");
                queue.Enqueue("a", content);
                content.title = "after";
                Assert.AreEqual("before", queue.Active.Content.title);
            }
        }

        [Test] public void BadgesCountAndNotify()
        {
            var board = new BadgeBoard();
            string changed = null;
            board.Changed += id => changed = id;
            board.Set("quests", 3);
            Assert.AreEqual(3, board.Count("quests"));
            Assert.AreEqual("quests", changed);
            changed = null;
            board.Set("quests", 3);
            Assert.IsNull(changed, "no event when unchanged");
            board.Set("quests", -5);
            Assert.AreEqual(0, board.Count("quests"));
            Assert.Throws<ArgumentException>(() => board.Set("", 1));
        }
    }
}

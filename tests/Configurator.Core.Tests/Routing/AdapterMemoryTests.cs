using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Xunit;

namespace Configurator.Core.Tests.Routing
{
    public class AdapterMemoryTests
    {
        private readonly AdapterMemory _memory = new AdapterMemory();

        private static AdapterInfo Adapter(string port, string serial) => new AdapterInfo(port, serial, "0403", "6001");
        private string Find(string port, params AdapterInfo[] present) => _memory.Find(port, present)?.Port;

        [Fact]
        public void RecognisesAnAdapterUnderAnotherName()
        {
            Assert.Null(Find("COM5"));
            Assert.Equal("COM5", Find("com5", Adapter("COM5", "A"), Adapter("COM7", "B")));
            Assert.Null(Find("COM5", Adapter("COM7", "B")));
            Assert.Equal("COM9", Find("COM5", Adapter("COM7", "B"), Adapter("COM9", "A")));
            // Its old name belongs to somebody else now.
            Assert.Equal("COM9", Find("COM5", Adapter("COM5", "B"), Adapter("COM9", "A")));
            // Another adapter was put in instead of it, and from then on counts.
            Assert.Equal("COM5", Find("COM5", Adapter("COM5", "C")));
            Assert.Equal("COM6", Find("COM5", Adapter("COM6", "C"), Adapter("COM9", "A")));
        }

        [Fact]
        public void WithoutASerialNumberOnlyTheNameCounts()
        {
            Assert.Equal("COM5", Find("COM5", Adapter("COM5", null)));
            Assert.Null(Find("COM5", Adapter("COM9", null)));
        }

        /// <summary>One adapter with two ports, of which one is chosen.</summary>
        [Fact]
        public void TheOtherPortOfTheSameAdapterIsNotTaken()
        {
            Assert.Equal("COM5", Find("COM5", Adapter("COM5", "A"), Adapter("COM6", "A")));
            Assert.Null(Find("COM5", Adapter("COM6", "A")));
        }

        [Fact]
        public void ANameThatWentToAnotherChosenAdapterIsNotTaken()
        {
            Find("COM5", Adapter("COM5", "A"), Adapter("COM9", "B"));
            Find("COM9", Adapter("COM5", "A"), Adapter("COM9", "B"));
            Assert.Equal("COM9", Find("COM5", Adapter("COM9", "A")));
            Assert.Null(Find("COM9", Adapter("COM9", "A")));
            _memory.Forget("COM5");
            Assert.Equal("COM9", Find("COM9", Adapter("COM9", "A")));
        }
    }
}

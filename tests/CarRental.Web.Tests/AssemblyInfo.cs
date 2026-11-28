// Each test class starts its own web host; Program sets Serilog's static bootstrap logger, which only one
// host at a time can freeze. Test classes therefore run one after another.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

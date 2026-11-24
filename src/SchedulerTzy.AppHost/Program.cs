var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres")
    .WithDataVolume("schedulertzy-pgdata");

var schedulerDb = postgres.AddDatabase("schedulerdb");

var redis = builder.AddRedis("cache");

builder.AddProject<Projects.SchedulerTzy_Web>("web")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(schedulerDb)
    .WaitFor(schedulerDb)
    .WithReference(redis)
    .WaitFor(redis);

builder.Build().Run();

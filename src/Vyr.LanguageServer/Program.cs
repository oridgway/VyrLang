// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.LanguageServer;

using var input = Console.OpenStandardInput();
using var output = Console.OpenStandardOutput();
using var transport = new JsonRpcTransport(input, output);
using var server = new LanguageServer(transport, log: Console.Error);
return await server.RunAsync().ConfigureAwait(false);

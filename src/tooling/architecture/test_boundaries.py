import json, tempfile, unittest
from pathlib import Path
from verify import check

def project(refs=(), packages=()):
    return {'references': list(refs), 'packages': list(packages), 'executable': False}

class EditionBoundaryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(); self.root = Path(self.temp.name)
    def tearDown(self): self.temp.cleanup()
    def test_shared_cannot_reference_full(self):
        graph = {'Shared/Modules/Api/Api.csproj': project(['AppHost/Full/Security/Security.csproj']), 'AppHost/Full/Security/Security.csproj': project()}
        with self.assertRaisesRegex(ValueError, 'forbidden Full'): check(graph, self.root)
    def test_shared_cannot_hide_sdk_in_transitive_library(self):
        graph = {'Shared/Persistence/Persistence.csproj': project(['Adapters/Adapter.csproj']), 'Adapters/Adapter.csproj': project(packages=['Npgsql'])}
        with self.assertRaisesRegex(ValueError, 'forbidden SDK'): check(graph, self.root)
    def test_neutral_persistence_cannot_depend_on_sqlite_sdk(self):
        with self.assertRaisesRegex(ValueError, 'forbidden SDK'):
            check({'Shared/Persistence/Persistence.csproj': project(packages=['Microsoft.EntityFrameworkCore.Sqlite'])}, self.root)
    def test_lite_cannot_depend_on_full_sdk(self):
        with self.assertRaisesRegex(ValueError, 'forbidden SDK'):
            check({'AppHost/Lite/Infrastructure/Infrastructure.csproj': project(packages=['VaultSharp'])}, self.root)
    def test_security_is_only_for_api_host(self):
        graph = {'AppHost/Full/Hosts/Worker/WorkerHost.csproj': project(['AppHost/Full/Security/Security.csproj']), 'AppHost/Full/Security/Security.csproj': project()}
        with self.assertRaisesRegex(ValueError, 'only the Full WebAPI'): check(graph, self.root)
    def test_lite_cannot_depend_on_typesense_adapter(self):
        graph = {'AppHost/Lite/Backend/Lite.csproj': project(['Shared/Integrations/Typesense/Typesense.csproj']), 'Shared/Integrations/Typesense/Typesense.csproj': project(packages=['Typesense'])}
        with self.assertRaisesRegex(ValueError, "forbidden SDK"):
            check(graph, self.root)
    def test_restored_transitive_sdk_fails_even_without_declared_reference(self):
        assets = self.root/'AppHost/Lite/Backend/obj/project.assets.json'; assets.parent.mkdir(parents=True)
        assets.write_text(json.dumps({'libraries': {'NATS.Client.Core/2.0': {}}}))
        with self.assertRaisesRegex(ValueError, 'restored graph'): check({}, self.root, True)
    def test_restored_lite_requires_embedded_search(self):
        assets = self.root / 'AppHost/Lite/Backend/obj/project.assets.json'
        assets.parent.mkdir(parents=True)
        assets.write_text(json.dumps({'libraries': {}}))
        with self.assertRaisesRegex(ValueError, 'missing Lucene'):
            check({}, self.root, True)
        assets.write_text(json.dumps({'libraries': {'Lucene.Net/4.8': {}}}))
        check({}, self.root, True)

    def test_required_restore_cannot_be_silently_skipped(self):
        with self.assertRaisesRegex(ValueError, 'Restore AppHost/Lite'): check({}, self.root, True)

class FinalBoundaryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
    def tearDown(self):
        self.temp.cleanup()
    def reject(self, graph, message):
        with self.assertRaisesRegex(ValueError, message):
            check(graph, self.root)
    def test_shared_cannot_hide_lite_dependency_transitively(self):
        self.reject({'Shared/Core/Core.csproj': project(['Adapter.csproj']), 'Adapter.csproj': project(['AppHost/Lite/Adapter.csproj']), 'AppHost/Lite/Adapter.csproj': project()}, 'shared code depends on edition')
    def test_full_cannot_reference_lite(self):
        self.reject({'AppHost/Full/Hosts/Worker/WorkerHost.csproj': project(['AppHost/Lite/Adapter.csproj']), 'AppHost/Lite/Adapter.csproj': project()}, 'Full depends on Lite')
    def test_full_security_is_restricted_even_through_another_host(self):
        security = 'AppHost/Full/Security/Security.csproj'
        api = 'AppHost/Full/Hosts/WebAPI/WebAPIHost.csproj'
        graph = {api: project([security]), security: project(), 'AppHost/Full/AppHostFull/AppHostFull.csproj': project([api])}
        check(graph, self.root)
        graph['AppHost/Full/Hosts/Worker/WorkerHost.csproj'] = project([api])
        self.reject(graph, 'Full security is owned by the WebAPI host')
    def test_core_cannot_reference_application_module(self):
        self.reject({'Shared/Core/Core.csproj': project(['Shared/Modules/Worker/Worker.csproj']), 'Shared/Modules/Worker/Worker.csproj': project()}, 'lower layer')
    def test_contracts_cannot_reference_implementation(self):
        self.reject({'Shared/Contracts/Contracts.csproj': project(['Shared/Core/Core.csproj']), 'Shared/Core/Core.csproj': project()}, 'contracts must not')
    def test_shared_cannot_reference_lucene(self):
        self.reject({'Shared/Core/Core.csproj': project(packages=['Lucene.Net'])}, 'forbidden SDK')
    def test_sdk_source_leak_is_rejected(self):
        source = self.root/'Shared/Contracts/Leaked.cs'
        source.parent.mkdir(parents=True)
        source.write_text('class Leaked { Lucene.Net.Index.IndexWriter Writer; }')
        self.reject({}, 'implementation in shared')
    def test_migration_runner_is_rejected(self):
        self.reject({'AppHost/Full/Adapter.csproj': project(packages=['FluentMigrator.Runner.Core'])}, 'historical migration')
    def test_typesense_cannot_be_referenced_by_other_full_host(self):
        self.reject({'AppHost/Full/Hosts/Worker/WorkerHost.csproj': project(['Shared/Integrations/Typesense/Typesense.csproj']), 'Shared/Integrations/Typesense/Typesense.csproj': project(packages=['Typesense'])}, 'Typesense is owned')
    def test_edition_owned_search_adapters_are_allowed(self):
        check({'AppHost/Lite/Infrastructure/Infrastructure.csproj': project(packages=['Lucene.Net']), 'AppHost/Full/Hosts/DataBridge/DataBridgeHost.csproj': project(['Shared/Integrations/Typesense/Typesense.csproj']), 'Shared/Integrations/Typesense/Typesense.csproj': project(packages=['Typesense'])}, self.root)

if __name__ == '__main__':
    unittest.main()

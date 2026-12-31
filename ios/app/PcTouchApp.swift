import SwiftUI

@main
struct PcTouchApp: App {
    @StateObject private var vm = PcTouchViewModel()
    @Environment(\.scenePhase) private var scenePhase

    var body: some Scene {
        WindowGroup {
            ContentView(vm: vm)
                .preferredColorScheme(.dark)
                .onChange(of: scenePhase) { newPhase in
                    if newPhase == .background { vm.onAppBackground() }
                    if newPhase == .active { vm.onAppForeground() }
                }
        }
    }
}

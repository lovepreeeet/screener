import SwiftUI

struct ContentView: View {
    @ObservedObject var vm: PcTouchViewModel
    @State private var showQrScanner = false
    @State private var showQrPaste = false
    @State private var qrText = ""
    @State private var pinTargetPc: DiscoveredPc?
    @State private var pinText = ""
    @State private var showKeyboard = false
    @State private var typedText = ""
    @State private var showToolbar = true

    var body: some View {
        if vm.isStreaming {
            mirrorView
        } else {
            homeView
        }
    }

    private var homeView: some View {
        NavigationStack {
            VStack(spacing: 16) {
                if let banner = vm.bannerText {
                    Text(banner)
                        .font(.footnote)
                        .foregroundColor(.cyan)
                        .padding(10)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Color(red: 0.12, green: 0.16, blue: 0.23))
                        .cornerRadius(10)
                }

                HStack(spacing: 10) {
                    Button("Scan PC QR") { showQrScanner = true }
                        .buttonStyle(.borderedProminent)
                        .frame(maxWidth: .infinity)
                    Button("Scan Wi-Fi") { vm.discoverLan() }
                        .buttonStyle(.bordered)
                }

                List {
                    Section("Paired PCs") {
                        if vm.pairedPcs.isEmpty {
                            Text("No paired PCs yet. Scan the QR code on Windows or tap a PC found on Wi-Fi below.")
                                .foregroundColor(.secondary)
                        } else {
                            ForEach(vm.pairedPcs) { pc in
                                HStack {
                                    VStack(alignment: .leading) {
                                        Text(pc.pcName).font(.headline)
                                        Text(pc.lanUrls.first ?? "").font(.caption).foregroundColor(.secondary)
                                    }
                                    Spacer()
                                    Button("Connect") { vm.connect(pc) }
                                        .buttonStyle(.bordered)
                                }
                                .swipeActions {
                                    Button("Unpair", role: .destructive) { vm.removePc(pc.pcId) }
                                }
                            }
                        }
                    }

                    Section(vm.isDiscovering ? "Found on Wi-Fi (Scanning...)" : "Found on Wi-Fi") {
                        if vm.discoveredPcs.isEmpty {
                            Text("Tap Scan Wi-Fi while on the same network as your PC.")
                                .font(.caption)
                                .foregroundColor(.secondary)
                        } else {
                            ForEach(vm.discoveredPcs) { pc in
                                HStack {
                                    VStack(alignment: .leading) {
                                        Text(pc.pcName).font(.headline)
                                        Text(pc.lanUrls.first ?? "").font(.caption).foregroundColor(.secondary)
                                    }
                                    Spacer()
                                    Button("Pair PIN") {
                                        pinText = ""
                                        pinTargetPc = pc
                                    }
                                    .buttonStyle(.borderedProminent)
                                }
                            }
                        }
                    }

                    Section {
                        Button("Advanced: Paste QR Payload JSON") { showQrPaste = true }
                            .font(.footnote)
                            .foregroundColor(.secondary)
                    }
                }
            }
            .padding()
            .navigationTitle("PC-Touch")
            .onAppear { vm.discoverLan() }
            .fullScreenCover(isPresented: $showQrScanner) {
                QrScannerView(
                    onCodeScanned: { code in
                        showQrScanner = false
                        // Support both native App QR JSON and iPhone Safari QR URL (#pair=<token>&pcId=...)
                        if code.trimmingCharacters(in: .whitespaces).hasPrefix("{") {
                            vm.pairWithQrJson(code)
                        } else if let url = URL(string: code), let frag = url.fragment {
                            let comps = URLComponents(string: "https://x?" + frag)
                            if let pin = comps?.queryItems?.first(where: { $0.name == "pair" })?.value {
                                vm.discoverLan()
                                vm.bannerText = "Scanned browser link — tap Pair PIN on your PC below with token/PIN."
                                qrText = pin
                            }
                        } else {
                            vm.pairWithQrJson(code)
                        }
                    },
                    onCancel: { showQrScanner = false }
                )
                .ignoresSafeArea()
            }
            .sheet(item: $pinTargetPc) { pc in
                VStack(spacing: 14) {
                    Text("Enter 6-Digit PIN").font(.headline)
                    Text("Enter the PIN shown inside PC-Touch on \(pc.pcName).").font(.footnote).foregroundColor(.secondary)
                    TextField("123456", text: $pinText)
                        .keyboardType(.numberPad)
                        .multilineTextAlignment(.center)
                        .font(.title2.monospacedDigit())
                        .textFieldStyle(.roundedBorder)
                    HStack {
                        Button("Cancel") { pinTargetPc = nil }
                        Spacer()
                        Button("Pair") {
                            vm.pairWithPin(pc: pc, pin: pinText)
                            pinTargetPc = nil
                        }
                        .buttonStyle(.borderedProminent)
                        .disabled(pinText.trimmingCharacters(in: .whitespaces).count < 6)
                    }
                }
                .padding()
            }
            .sheet(isPresented: $showQrPaste) {
                VStack(spacing: 12) {
                    Text("Paste Pairing QR JSON").font(.headline)
                    TextEditor(text: $qrText)
                        .frame(height: 160)
                        .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color.gray.opacity(0.4)))
                    HStack {
                        Button("Cancel") { showQrPaste = false }
                        Spacer()
                        Button("Pair") {
                            vm.pairWithQrJson(qrText)
                            qrText = ""
                            showQrPaste = false
                        }
                        .buttonStyle(.borderedProminent)
                    }
                }
                .padding()
            }
        }
    }

    private var mirrorView: some View {
        GeometryReader { geo in
            ZStack {
                Color.black.ignoresSafeArea()
                MetalVideoView(webrtc: vm.webrtc)
                    .scaleEffect(vm.zoom)
                    .offset(vm.pan)
                    .ignoresSafeArea()
                    .gesture(
                        SpatialTapGesture(count: 2).onEnded { val in
                            handleTap(at: val.location, size: geo.size, isDouble: true)
                        }
                        .exclusively(before: SpatialTapGesture(count: 1).onEnded { val in
                            handleTap(at: val.location, size: geo.size, isDouble: false)
                        })
                    )
                    .simultaneousGesture(
                        LongPressGesture(minimumDuration: 0.45).onEnded { _ in
                            vm.webrtc.sendInput(BinaryInputCodec.mouseButton(button: BinaryInputCodec.btnRight, action: BinaryInputCodec.actionClick))
                        }
                    )
                    .simultaneousGesture(
                        MagnificationGesture().onChanged { scale in
                            vm.zoom = max(1.0, min(4.0, scale))
                            if vm.zoom <= 1.02 { vm.pan = .zero }
                        }
                    )
                    .simultaneousGesture(
                        DragGesture(minimumDistance: 10).onChanged { val in
                            if vm.isMouseMode {
                                vm.webrtc.sendInput(BinaryInputCodec.pointerRel(
                                    dx: Float(val.translation.width * 0.2),
                                    dy: Float(val.translation.height * 0.2)
                                ))
                            } else if vm.zoom > 1.05 {
                                vm.pan = val.translation
                            } else {
                                let p = mapTouch(val.location, size: geo.size)
                                if p.inside {
                                    vm.webrtc.sendInput(BinaryInputCodec.pointerAbs(
                                        flags: BinaryInputCodec.flagMove | BinaryInputCodec.flagDown,
                                        button: BinaryInputCodec.btnLeft,
                                        nx: Float(p.nx), ny: Float(p.ny)
                                    ))
                                }
                            }
                        }.onEnded { val in
                            if !vm.isMouseMode && vm.zoom <= 1.05 {
                                let p = mapTouch(val.location, size: geo.size)
                                if p.inside {
                                    vm.webrtc.sendInput(BinaryInputCodec.pointerAbs(
                                        flags: BinaryInputCodec.flagUp,
                                        button: BinaryInputCodec.btnLeft,
                                        nx: Float(p.nx), ny: Float(p.ny)
                                    ))
                                } else {
                                    vm.webrtc.sendInput(BinaryInputCodec.releaseAll())
                                }
                            }
                        }
                    )

                VStack {
                    HStack(spacing: 8) {
                        Button(showToolbar ? "Hide" : "Tools") { showToolbar.toggle() }
                            .foregroundColor(.cyan)
                        if showToolbar {
                            Button(vm.isMouseMode ? "Mouse" : "Touch") { vm.isMouseMode.toggle() }
                            Button("Keys") { showKeyboard = true }
                            Button("Esc") { vm.sendSpecialKey(0x01) }
                            Button("Win") { vm.sendSpecialKey(0x5B, extended: true) }
                            if vm.zoom > 1.05 {
                                Button("1x") { vm.zoom = 1.0; vm.pan = .zero }.foregroundColor(.yellow)
                            }
                            Button("Disconnect") { vm.disconnect() }.foregroundColor(.red)
                        }
                    }
                    .font(.caption)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 6)
                    .background(Color.black.opacity(0.75))
                    .cornerRadius(20)
                    .padding(.top, 8)
                    Spacer()
                    HStack {
                        Text("\(vm.activePcName) · \(vm.statusText)")
                            .font(.caption2)
                            .padding(.horizontal, 8)
                            .padding(.vertical, 4)
                            .background(Color.black.opacity(0.6))
                            .cornerRadius(6)
                        Spacer()
                    }
                    .padding(10)
                }
            }
            .sheet(isPresented: $showKeyboard) {
                VStack(spacing: 12) {
                    Text("Send Text / Keyboard").font(.headline)
                    TextField("Type text to send to Windows...", text: $typedText)
                        .textFieldStyle(.roundedBorder)
                    HStack {
                        Button("Bksp") { vm.sendSpecialKey(0x0E) }
                        Button("Enter") { vm.sendSpecialKey(0x1C) }
                        Spacer()
                        Button("Send") {
                            vm.sendText(typedText)
                            typedText = ""
                            showKeyboard = false
                        }
                        .buttonStyle(.borderedProminent)
                    }
                }
                .padding()
            }
        }
    }

    private func handleTap(at point: CGPoint, size: CGSize, isDouble: Bool) {
        let action = isDouble ? BinaryInputCodec.actionDoubleClick : BinaryInputCodec.actionClick
        if !vm.isMouseMode {
            let mapped = mapTouch(point, size: size)
            guard mapped.inside else { return }
            vm.webrtc.sendInput(BinaryInputCodec.pointerAbs(
                flags: BinaryInputCodec.flagMove, button: BinaryInputCodec.btnNone,
                nx: Float(mapped.nx), ny: Float(mapped.ny)
            ))
        }
        vm.webrtc.sendInput(BinaryInputCodec.mouseButton(button: BinaryInputCodec.btnLeft, action: action))
    }

    private func mapTouch(_ point: CGPoint, size: CGSize) -> NormalizedPoint {
        ViewportCoordinateMapper.mobileToNormalized(
            viewW: Double(size.width),
            viewH: Double(size.height),
            streamW: vm.streamWidth,
            streamH: vm.streamHeight,
            zoom: Double(vm.zoom),
            panX: Double(vm.pan.width),
            panY: Double(vm.pan.height),
            touchX: Double(point.x),
            touchY: Double(point.y)
        )
    }
}

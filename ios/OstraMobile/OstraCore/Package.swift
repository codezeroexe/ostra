// swift-tools-version:5.10
import PackageDescription

let package = Package(
    name: "OstraCore",
    platforms: [.iOS(.v17), .macOS(.v14)],
    products: [.library(name: "OstraCore", targets: ["OstraCore"])],
    targets: [
        .target(name: "OstraCore"),
        .testTarget(name: "OstraCoreTests", dependencies: ["OstraCore"]),
    ]
)
